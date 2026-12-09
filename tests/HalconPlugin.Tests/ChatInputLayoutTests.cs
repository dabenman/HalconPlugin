using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task InputLayoutFitsChatWidthsAndSupportsDarkKeyboardInteraction()
    {
        await using var client = Open("v3-layout");
        await client.Start();
        string sid = Get(await client.Tool("halcon_create_session", new { name = "需要你提供一個區域" }), "id");
        var image = await client.Tool("halcon_import_image", new { sessionId = sid, path = Image, preview = false });
        var opened = await client.Tool("halcon_request_interaction", new { sessionId = sid,
            question = "請框選左上角的迴紋針", imageIds = new[] { Get(image, "id") },
            operations = new[] { "rectangle", "rotated_rectangle", "answer" } });
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync();
        foreach (int width in new[] { 375, 768, 1440 })
        {
            await page.SetViewportSizeAsync(width, 1000);
            await page.GotoAsync(Get(opened, "browser_url"));
            await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            await Expect(page.Locator("button[data-mode=point]")).ToBeHiddenAsync();
            await page.Locator("#scene").FocusAsync();
            string before = await page.Locator("#world").GetAttributeAsync("transform") ?? "";
            await page.Keyboard.PressAsync("ArrowRight");
            Assert.NotEqual(before, await page.Locator("#world").GetAttributeAsync("transform"));
            await page.Keyboard.PressAsync("+");
            await page.Locator("#fit").ClickAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "v3-input-" + width + ".png"), FullPage = true });
        }
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark, ReducedMotion = ReducedMotion.Reduce });
        Assert.True(await page.EvaluateAsync<bool>("matchMedia('(prefers-reduced-motion: reduce)').matches"));
        Assert.Equal("rgb(236, 241, 244)", await page.EvaluateAsync<string>("getComputedStyle(document.body).color"));
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "v3-input-dark.png"), FullPage = true });
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(50, 0, 1)]
    public async Task EvaluationDistinguishesDuplicatesFromFalsePositives(int secondPosition, int duplicateCount, int falsePositiveCount)
    {
        await using var client = Open("v3-evaluation-negative");
        await client.Start();
        string sid = Get(await client.Tool("halcon_create_session", new { name = "One-to-one evaluation" }), "id");
        string referencePath = Path.Combine(Evidence, "reference-" + Contract.Id() + ".json");
        Contract.Write(referencePath, new { expected = new[] { new Position(0, 0), new Position(10, 10) } });
        string reference = Get(await client.Tool("halcon_import_file", new { sessionId = sid, path = referencePath }), "id");
        var saved = await client.Tool("halcon_save_script", new { sessionId = sid, engine = "hscript", name = "points.hscript",
            sourceFormat = "body", userFormatStatement = "Use hscript",
            script = $"write_tuple ([0,{secondPosition}], 'rows.tup')\nwrite_tuple ([0,{secondPosition}], 'columns.tup')" });
        var start = await client.Tool("halcon_run_script", new { sessionId = sid, scriptVersionId = Get(saved, "id"),
            outputs = new[] { new Output("rows.tup", "tuple"), new Output("columns.tup", "tuple") } });
        var run = await client.WaitForRun(sid, Get(start, "id"));
        Assert.Equal("completed", run.Result.State);
        var evaluated = await client.Tool("halcon_evaluate_run", new { sessionId = sid, runId = run.Id,
            checks = new[] { new NumericCheck("rows.tup", Expected: 2, Count: true) },
            positions = new PositionCheck("rows.tup", "columns.tup", reference) });
        Assert.Equal("failed", Get(evaluated, "verification"));
        var positions = evaluated.GetProperty("positions");
        Assert.Equal(1, positions.GetProperty("missed").GetInt32());
        Assert.Equal(duplicateCount, positions.GetProperty("duplicates").GetInt32());
        Assert.Equal(falsePositiveCount, positions.GetProperty("false_positives").GetInt32());
        Assert.Equal("failed", (await client.WaitForRun(sid, run.Id)).Result.Verification);
    }
}
