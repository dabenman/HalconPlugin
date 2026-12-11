using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task ReviewModeAutoLoadsDetectionsAllowsMarkingFalsePositivesAndAddingMissedBoxes()
    {
        await using var client = Open("v3-review-mode");
        await client.Start();

        // 1. Discoverable in halcon_list_ui_modes
        var modes = await client.Tool("halcon_list_ui_modes", new { });
        Assert.Contains(modes.GetProperty("modes").EnumerateArray(), m => Get(m, "id") == "review");

        // 2. Import 2 images (proves multi-image review filmstrip + bounding box triage) and run detection
        string sid = Get(await client.Tool("halcon_create_session", new { name = "Review Triage Test" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = Image, preview = true }), "id");
        string imageId2 = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = Image, preview = true }), "id");
        var template = await client.Tool("halcon_get_template", new { name = "parameterized", engine = "hscript" });
        var saved = await client.Tool("halcon_save_script", new
        {
            sessionId = sid,
            engine = "hscript",
            name = "detect.hscript",
            script = Get(template, "script"),
            userFormatStatement = "Use hscript",
            defaultParameters = new { threshold_min = 0, threshold_max = 120, min_area = 2000.0, polarity = "dark" }
        });
        var started = await client.Tool("halcon_run_script", new
        {
            sessionId = sid,
            scriptVersionId = Get(saved, "id"),
            inputs = new[] { new { name = "source", kind = "image", id = imageId } },
            outputs = new[]
            {
                new Output("detected-regions.hobj", "region", OverlayOn: "source"),
                new Output("count.tup", "tuple")
            }
        });
        var run = await client.WaitForRun(sid, Get(started, "id"));
        Assert.True(run.Result.State == "completed", run.Result.Message);
        int detectedCount = ((JsonElement)run.Result.Data!).GetProperty("_objects").GetArrayLength();
        Assert.True(detectedCount >= 2, $"Expected at least 2 detections, got {detectedCount}");

        // 3. Open multi-image review interaction using reviewRunId -> auto-extracts bounding boxes from _objects
        var interaction = await client.Tool("halcon_request_interaction", new
        {
            sessionId = sid,
            question = "請點選誤判的框並補框漏抓的瑕疵。",
            imageIds = new[] { imageId, imageId2 },
            uiMode = "review",
            reviewRunId = run.Id
        });
        var req = interaction.GetProperty("interaction");
        string interactionId = Get(req, "id");
        string url = Get(interaction, "browser_url");
        var boxes = req.GetProperty("ui_options").GetProperty("review_boxes");
        Assert.Equal(detectedCount, boxes.GetArrayLength());
        string firstBoxId = Get(boxes[0], "id");

        // 4. Drive the interactive review UI in Playwright
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 820 } });
        await page.GotoAsync(url);
        await page.WaitForSelectorAsync("#reviewPanel:not([hidden])");
        await page.WaitForSelectorAsync("#filmstripBar:not([hidden])");
        await page.WaitForSelectorAsync($"#reviewList li[data-box-id='{firstBoxId}']");

        // Mark first box as False Positive by clicking its toggle button
        await page.ClickAsync($"#reviewList li[data-box-id='{firstBoxId}'] button.review-toggle");
        await page.WaitForSelectorAsync($"#reviewList li[data-box-id='{firstBoxId}'].fp");
        await page.WaitForSelectorAsync($"g.review-box.fp[data-box-id='{firstBoxId}']");

        // Add a Missed defect box via the quick button + dragging near the center of the image
        await page.ClickAsync("#reviewAddMissed");
        var sceneBox = await page.Locator("#scene").BoundingBoxAsync();
        Assert.NotNull(sceneBox);
        float cx = sceneBox!.X + sceneBox.Width / 2f;
        float cy = sceneBox.Y + sceneBox.Height / 2f;
        await page.Mouse.MoveAsync(cx - 40, cy - 40);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(cx + 40, cy + 40);
        await page.Mouse.UpAsync();
        await page.ClickAsync("#saveRoi");
        await page.WaitForSelectorAsync("#roiList li");

        // Submit review
        await page.ClickAsync("#complete");
        await page.WaitForSelectorAsync("#completed:not([hidden])");

        // 5. Verify structured review_feedback returned by halcon_get_interaction
        var completed = await client.Tool("halcon_get_interaction", new { sessionId = sid, interactionId });
        Assert.Equal("completed", Get(completed, "state"));
        var fb = completed.GetProperty("review_feedback");
        Assert.Equal(run.Id, Get(fb, "run_id"));
        Assert.Equal(detectedCount - 1, fb.GetProperty("confirmed").GetArrayLength());
        Assert.Single(fb.GetProperty("false_positives").EnumerateArray());
        Assert.Equal(firstBoxId, Get(fb.GetProperty("false_positives")[0], "id"));
        Assert.Single(fb.GetProperty("missed").EnumerateArray());
    }
}
