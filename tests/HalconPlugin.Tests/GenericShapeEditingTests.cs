using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task PointLineAndPolygonAreEditableVisualAnswers()
    {
        await using var client = Open("v2-generic-ui");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Generic geometry" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var opened = await client.Tool("halcon_request_interaction", new
        {
            sessionId, question = "指出參考點、量測線和處理範圍", imageIds = new[] { imageId },
            operations = new[] { "point", "line", "polygon" }
        });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1420, Height = 1000 } });
        await page.GotoAsync(Get(opened, "browser_url"));
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await page.Locator("button[data-mode=point]").ClickAsync();
        var point = await Screen(page, 120, 130);
        await page.Mouse.ClickAsync(point[0], point[1]);
        await page.Locator("#saveRoi").ClickAsync();
        await page.Locator("#clear").ClickAsync();
        await page.Locator("button[data-mode=line]").ClickAsync();
        await Drag(page, await Screen(page, 200, 220), await Screen(page, 280, 310));
        await page.Locator("#saveRoi").ClickAsync();
        await page.Locator("#clear").ClickAsync();
        await page.Locator("button[data-mode=polygon]").ClickAsync();
        foreach (var vertex in new[] { (350, 350), (350, 460), (440, 420) })
        {
            var p = await Screen(page, vertex.Item1, vertex.Item2);
            await page.Mouse.ClickAsync(p[0], p[1]);
        }
        await page.Locator("#finishPolygon").ClickAsync();
        await page.Locator("#saveRoi").ClickAsync();
        var state = await client.Tool("halcon_get_session", new { sessionId });
        var rois = state.GetProperty("rois").Deserialize<Roi[]>(Contract.Json)!;
        Assert.Equal(new[] { "point", "line", "polygon" }, rois.Select(r => r.Geometry.Shape));
        Assert.Equal(new[] { "區域 A", "區域 B", "區域 C" }, rois.Select(r => r.Name));
        Assert.InRange(Math.Abs(rois[0].Geometry.Row - 120), 0, .5);
        Assert.InRange(Math.Abs(rois[1].Geometry.Points![1].Column - 310), 0, .5);
        Assert.Equal(3, rois[2].Geometry.Points!.Length);
        await Expect(page.Locator("#roiList li")).ToHaveCountAsync(3);
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "v2-generic-selections.png"), FullPage = true });
        await page.Locator("#complete").ClickAsync();
        await Expect(page.Locator("#completed")).ToBeVisibleAsync();
        var answer = await client.Tool("halcon_get_interaction", new
        {
            sessionId, interactionId = Get(opened.GetProperty("interaction"), "id")
        });
        Assert.Equal(3, answer.GetProperty("selection_snapshots").GetArrayLength());
        Assert.Equal("completed", Get(answer, "state"));
    }
}
