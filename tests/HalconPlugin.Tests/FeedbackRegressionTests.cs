using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task SlowPreviewKeepsInput()
    {
        await using var client = Open("late-preview");
        await client.Start();
        string sid = Get(await client.Tool("halcon_create_session", new { name = "Clip path" }), "id");
        await client.Tool("halcon_import_image", new { sessionId = sid, path = Image });
        string url = Get(await client.Tool("halcon_open_workbench", new { sessionId = sid }), "browser_url");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1460, Height = 1050 } });
        var allowPreview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/preview/*", async route =>
        {
            await allowPreview.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await route.ContinueAsync();
        });
        await page.GotoAsync(url);
        await Expect(page.Locator("#imageMeta")).ToContainTextAsync("830 × 822");
        await Expect(page.Locator("#scene")).ToHaveAttributeAsync("aria-busy", "true");
        await page.Locator("#coordinates summary").ClickAsync();
        if (await page.Locator("#row").IsDisabledAsync()) allowPreview.TrySetResult();
        var roi = Fixture().Golden;
        await page.Locator("#roiName").FillAsync("Golden-A");
        await page.Locator("#row").FillAsync(N(roi.Row));
        await page.Locator("#column").FillAsync(N(roi.Column));
        await page.Locator("#halfWidth").FillAsync(N(roi.HalfWidth));
        await page.Locator("#halfHeight").FillAsync(N(roi.HalfHeight));
        await page.Locator("#angle").FillAsync(N(roi.Angle * 180 / Math.PI));
        allowPreview.TrySetResult();
        await Expect(page.Locator("#scene")).ToHaveAttributeAsync("aria-busy", "false");
        await Expect(page.Locator("#saveRoi")).ToBeVisibleAsync(new() { Timeout = 3000 });
        await page.Locator("#saveRoi").ClickAsync();
        await Expect(page.Locator("#roiList")).ToContainTextAsync("Golden-A");
    }

    [Fact]
    public async Task EmptySessionCanRequestFirstImageUpload()
    {
        await using var client = Open("empty-upload");
        await client.Start();
        string sid = Get(await client.Tool("halcon_create_session", new { name = "Empty upload" }), "id");
        var res = await client.Tool("halcon_request_interaction", new
        {
            sessionId = sid,
            question = "請提供參考影像",
            operations = new[] { "image" }
        });
        var interaction = res.GetProperty("interaction");
        Assert.Equal("pending", Get(interaction, "state"));
        Assert.True(!interaction.TryGetProperty("ui_mode", out var mode) || mode.ValueKind == JsonValueKind.Null);
        Assert.Empty(interaction.GetProperty("image_ids").EnumerateArray());
        Assert.Equal("image", interaction.GetProperty("operations")[0].GetString());

        // Multi-image modes still enforce minimum image requirements
        string multiErr = await client.Error("halcon_request_interaction", new
        {
            sessionId = sid,
            question = "請提供兩張影像",
            uiMode = "split",
            operations = new[] { "rectangle", "image" }
        });
        Assert.Equal("image_required", multiErr);

        // Item 7: Workbench embedded ui/initialize version matches server_version (single source)
        var status = await client.Tool("halcon_get_server_status", new { });
        string serverVersion = Get(status, "server_version");
        string markup = Get((await client.Request("resources/read", new { uri = "ui://halcon/workbench.html" })).GetProperty("contents")[0], "text");
        Assert.Contains($"data-app-version=\"{serverVersion}\"", markup);
        Assert.DoesNotContain("\"0.3.8\"", markup);
    }

    [Fact]
    public async Task ColdStartWorkbenchOpensReliably()
    {
        int iterations = 1;
        if (int.TryParse(Environment.GetEnvironmentVariable("HALCON_COLD_START_ITERATIONS"), out int parsed))
            iterations = Math.Clamp(parsed, 1, 100);

        for (int i = 0; i < iterations; i++)
        {
            await using var client = Open($"cold-start-{i}");
            await client.Start();
            var opened = await client.Call("halcon_open_chat_attachment", new
            {
                file = new { name = "clip.png", resourceUri = "host-resource://clip" }
            });
            var task = opened.GetProperty("structuredContent");
            Assert.Equal("preview", Get(task, "preview_policy"));
            Assert.StartsWith("http://127.0.0.1:", Get(task, "browser_url"));
        }
    }
}
