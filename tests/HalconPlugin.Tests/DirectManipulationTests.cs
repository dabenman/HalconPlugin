using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    static Task<float[]> Screen(IPage page, double row, double column) => page.EvaluateAsync<float[]>("""
        ({row,column}) => {
            const p = new DOMPoint(column,row).matrixTransform(document.getElementById("world").getScreenCTM());
            return [p.x,p.y];
        }
        """, new { row, column });

    static async Task Drag(IPage page, float[] from, float[] to)
    {
        await page.Mouse.MoveAsync(from[0], from[1]);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(to[0], to[1], new() { Steps = 8 });
        await page.Mouse.UpAsync();
    }

    [Fact]
    public async Task RotateResizeAndMoveUseOriginalImageCoordinates()
    {
        await using var client = Open("v2-direct-edit");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Direct rectangle editing" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var opened = await client.Tool("halcon_request_interaction", new
        {
            sessionId, question = "請選取需要處理的範圍", imageIds = new[] { imageId }
        });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1460, Height = 1050 } });
        await page.GotoAsync(Get(opened, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        double maximumError = 0;
        foreach (string scaleText in new[] { "0.25", "1", "4" })
        {
            await page.Locator("#fit").ClickAsync();
            await page.Locator("#zoom").SelectOptionAsync(scaleText);
            await page.Locator("#clear").ClickAsync();
            await page.Locator("button[data-mode=rotated_rectangle]").ClickAsync();
            await Expect(page.Locator("button[data-mode=rotated_rectangle]")).ToHaveAttributeAsync("aria-pressed", "true");
            await Drag(page, await Screen(page, 390, 390), await Screen(page, 430, 450));
            await page.Locator("#roiName").FillAsync("Direct " + scaleText);
            await page.Locator("button[data-mode=pan]").ClickAsync();
            var rotate = (await page.Locator("[data-handle=rotate]").BoundingBoxAsync())!;
            double scale = double.Parse(scaleText, System.Globalization.CultureInfo.InvariantCulture);
            await Drag(page, [rotate.X + rotate.Width / 2, rotate.Y + rotate.Height / 2],
                await Screen(page, 410, 420 + 20 + 26 / scale));
            await page.Locator("#saveRoi").ClickAsync();
            await Expect(page.Locator("#saveRoi")).ToBeEnabledAsync();
            var corner = (await page.Locator("[data-handle=resize][data-x='1'][data-y='1']").BoundingBoxAsync())!;
            await Drag(page, [corner.X + corner.Width / 2, corner.Y + corner.Height / 2],
                await Screen(page, 460, 390));
            await page.Locator("#saveRoi").ClickAsync();
            await Expect(page.Locator("#saveRoi")).ToBeEnabledAsync();
            await Drag(page, await Screen(page, 425, 415), await Screen(page, 430, 422));
            await page.Locator("#saveRoi").ClickAsync();
            await Expect(page.Locator("#saveRoi")).ToBeEnabledAsync();
            var task = await client.Tool("halcon_get_session", new { sessionId });
            var roi = task.GetProperty("rois").Deserialize<Roi[]>(Contract.Json)!.Single(r => r.Name == "Direct " + scaleText);
            foreach (double error in new[] { roi.Geometry.Row - 425, roi.Geometry.Column - 422,
                roi.Geometry.HalfWidth - 40, roi.Geometry.HalfHeight - 25 })
            {
                maximumError = Math.Max(maximumError, Math.Abs(error));
                Assert.InRange(Math.Abs(error), 0, .5);
            }
            Assert.InRange(Math.Abs(roi.Geometry.Angle + Math.PI / 2), 0, .02);
            Assert.Equal("rotated_rectangle", roi.Geometry.Shape);
            Assert.Equal("selection", roi.Role);
        }
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "v2-selection-editor.png"), FullPage = true });
        Contract.Write(Path.Combine(Evidence, "v2-direct-edit.json"), new { maximumError, zoom = new[] { 25, 100, 400 } });
    }
}
