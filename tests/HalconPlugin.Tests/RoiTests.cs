using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task RealPointerCoordinatesSurviveZoomAndPan()
    {
        await using var client = Open("roi-browser");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "ROI coordinates" }), "id");
        await client.Tool("halcon_import_image", new { sessionId, path = Image });
        string url = Get(await client.Tool("halcon_open_workbench", new { sessionId }), "browser_url");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1460, Height = 1050 } });
        await page.GotoAsync(url);
        await Expect(page.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        double maxError = 0;
        foreach (string scale in new[] { "0.25", "1", "4" })
        {
            await page.Locator("#fit").ClickAsync();
            await page.Locator("#zoom").SelectOptionAsync(scale);
            var viewport = (await page.Locator("#scene").BoundingBoxAsync())!;
            await page.Locator("button[data-mode=pan]").ClickAsync();
            await page.Keyboard.DownAsync("Space");
            await page.Mouse.MoveAsync(viewport.X + viewport.Width / 2, viewport.Y + viewport.Height / 2);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync(viewport.X + viewport.Width / 2 + 12, viewport.Y + viewport.Height / 2 - 6);
            await page.Mouse.UpAsync();
            await page.Keyboard.UpAsync("Space");
            foreach (string mode in new[] { "rectangle", "rotated_rectangle" })
            {
                string name = mode + " " + scale;
                await page.Locator("#clear").ClickAsync();
                await page.Locator($"button[data-mode=\"{mode}\"]").ClickAsync();
                var screen = await page.EvaluateAsync<float[]>("""
                    () => {
                        const t = document.getElementById("world").getScreenCTM();
                        const a = new DOMPoint(370, 370).matrixTransform(t);
                        const b = new DOMPoint(458, 450).matrixTransform(t);
                        return [a.x, a.y, b.x, b.y];
                    }
                    """);
                await page.Mouse.MoveAsync(screen[0], screen[1]);
                await page.Mouse.DownAsync();
                await page.Mouse.MoveAsync(screen[2], screen[3], new() { Steps = 6 });
                await page.Mouse.UpAsync();
                await page.Locator("#roiName").FillAsync(name);
                if (mode == "rotated_rectangle")
                {
                    if (!await page.Locator("#angle").IsVisibleAsync())
                        await page.Locator("#coordinates summary").ClickAsync();
                    await page.Locator("#angle").FillAsync("30");
                }
                await page.Locator("#saveRoi").ClickAsync();
                await Expect(page.Locator("#roiList")).ToContainTextAsync(name);
                var session = await client.Tool("halcon_get_session", new { sessionId });
                var rai = session.GetProperty("rois").Deserialize<Roi[]>(Contract.Json)!.Single(r => r.Name == name);
                foreach (var delta in new[] { rai.Geometry.Row - 410, rai.Geometry.Column - 414,
                    rai.Geometry.HalfWidth - 44, rai.Geometry.HalfHeight - 40 })
                {
                    maxError = Math.Max(maxError, Math.Abs(delta));
                    Assert.InRange(Math.Abs(delta), 0, .5);
                }
                Assert.Equal(mode, rai.Geometry.Shape);
            }
        }
        Contract.Write(Path.Combine(Evidence, "roi-zoom.json"), new { zoom = new[] { 25, 100, 400 }, maxError });
    }

    [Fact]
    public async Task RoiRolesRevisionsAndModelReuse()
    {
        await using var client = Open("roi-revisions");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "ROI versions" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var opened = await client.Call("halcon_open_workbench", new { sessionId });
        string viewToken = Get(opened.GetProperty("_meta"), "view_token");

        Task<JsonElement> Ui(string action, object payload) =>
            client.Tool("halcon_ui_action", new { viewToken, action, payload });

        async Task<Roi> Save(string name, string role, Geometry geometry, Roi? previous = null) =>
            (await Ui("save_roi", new { id = previous?.Id, revision = previous?.Revision,
                image_id = imageId, name, role, geometry = JsonSerializer.SerializeToElement(geometry, Contract.Json) }))
            .Deserialize<Roi>(Contract.Json)!;

        var golden = await Save("Left golden", "template", Fixture().Golden);
        var search = await Save("Upper left", "search", new(210, 240, 230, 190));
        var overlap = await Save("Overlap", "search", new(215, 245, 225, 185));
        var exclude = await Save("Bottom-right exception", "exclude", new(125, 183, 15, 15));
        Assert.Equal("I1/R1", golden.Code);
        Assert.Equal("I1/R4", exclude.Code);
        await Ui("confirm", new[] { golden, search, overlap, exclude }.Select(r => new { id = r.Id, revision = r.Revision }));
        Assert.Equal("roi_confirmation_required", await client.Error("halcon_start_run", new
        {
            sessionId, engine = "hdev", kind = "matching", imageId, templates = new[] { "the red one" }
        }));

        async Task<Run> Run(string[]? include, string[]? skip)
        {
            var started = await client.Tool("halcon_start_run", new
            {
                sessionId, engine = "hdev", kind = "matching", imageId, templates = new[] { golden.Code },
                search = include, exclude = skip
            });
            var result = await client.WaitForRun(sessionId, Get(started, "run_id"));
            Assert.True(result.Result.State == "completed", result.Result.Message);
            return result;
        }

        var original = await Run(null, null);
        Assert.Equal(13, ((JsonElement)original.Result.Data!).GetProperty("detections").GetArrayLength());
        var union = await Run([search.Code, overlap.Code], null);
        var subtraction = await Run([search.Code, overlap.Code], [exclude.Code]);
        var inUnion = ((JsonElement)union.Result.Data!).GetProperty("detections").Deserialize<Detection[]>(Contract.Json)!;
        var inSubtraction = ((JsonElement)subtraction.Result.Data!).GetProperty("detections").Deserialize<Detection[]>(Contract.Json)!;
        Assert.Contains(inUnion, hit => exclude.Geometry.Contains(hit.Row, hit.Column));
        Assert.Equal(inUnion.Length - 1, inSubtraction.Length);
        Assert.Equal(inUnion.Length, inUnion.Select(hit => hit.DetectionId).Distinct().Count());
        await Ui("delete_roi", new { id = search.Id, revision = search.Revision });
        var newest = await Save("No hits", "search", new(18, 780, 8, 8));
        Assert.Equal("I1/R5", newest.Code);
        await Ui("confirm", new[] { new { id = newest.Id, revision = newest.Revision } });
        var noMatch = await Run([newest.Code], null);
        Assert.Equal("no_match", noMatch.Result.Algorithm);
        Assert.Equal("not_evaluated", noMatch.Result.Verification);
        Assert.Equal(original.Input.Models![0].Id, noMatch.Input.Models![0].Id);

        var filtered = await Run([overlap.Code, overlap.Code], [exclude.Code]);
        var hits = ((JsonElement)filtered.Result.Data!).GetProperty("detections").Deserialize<Detection[]>(Contract.Json)!;
        Assert.NotEmpty(hits);
        Assert.All(hits, d => Assert.True(overlap.Geometry.Contains(d.Row, d.Column) && !exclude.Geometry.Contains(d.Row, d.Column)));
        Assert.Equal(hits.Length, hits.Select(d => d.DetectionId).Distinct().Count());
        var changed = await Save("Revised golden", "template", golden.Geometry with { HalfWidth = golden.Geometry.HalfWidth - 5 }, golden);
        Assert.False(changed.Confirmed);
        Assert.Equal(2, changed.Revision);
        Assert.Equal("I1/R1", changed.Code);
        var state = await client.Tool("halcon_get_session", new { sessionId });
        Assert.True(state.GetProperty("models")[0].GetProperty("stale").GetBoolean());
        Assert.Equal(1, original.Input.Templates![0].Revision);
        Contract.Write(Path.Combine(Evidence, "roi-revisions.json"), new
        {
            goldenRevision = changed.Revision, stableCode = changed.Code, newCode = newest.Code,
            reusedModel = original.Input.Models[0].Id == noMatch.Input.Models[0].Id, oldModelStale = true
        });
    }
}

