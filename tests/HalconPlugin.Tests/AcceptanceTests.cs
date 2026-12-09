using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    static readonly string Root = FindRoot();
    static readonly string Image = Environment.GetEnvironmentVariable("HALCON_ACCEPTANCE_IMAGE") ??
        Path.Combine(new HalconInstallation().Examples, "images", "clip.png");
    static readonly string Evidence = Path.GetFullPath(Environment.GetEnvironmentVariable("HALCON_TEST_ARTIFACTS") ??
        Path.Combine(Root, "TestResults"));

    static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "HalconPlugin.slnx")))
            directory = directory.Parent ?? throw new InvalidOperationException("Cannot find repository root.");
        return directory.FullName;
    }

    static McpHarness Open(string name)
    {
        string output = Path.Combine(Evidence, name + "-" + Contract.Id());
        Directory.CreateDirectory(output);
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string? package = Environment.GetEnvironmentVariable("HALCON_TEST_PACKAGE");
        if (package is not null)
            return new McpHarness(Path.Combine(package, "server/win-x64/HalconPlugin.Server.exe"),
                Path.Combine(package, "server/win-x64/worker/HalconPlugin.Worker.exe"), output);
        string Binary(string component) => Path.Combine(Root, "src", "HalconPlugin." + component,
            "bin", config, "net10.0", "HalconPlugin." + component + ".exe");
        return new McpHarness(Binary("Server"), Binary("Worker"), output);
    }

    sealed record Clip(string ImageSha256, Geometry Golden, Position[] Expected, double PositionTolerancePixels);
    static Clip Fixture() => Contract.Read<Clip>(Path.Combine(Root, "tests", "fixtures", "clip-acceptance.json"));

    static string Get(JsonElement json, string key) => json.GetProperty(key).GetString()!;

    [Theory]
    [InlineData(0.25)]
    [InlineData(1)]
    [InlineData(4)]
    public void GeometryUsesHalconRotation(double scale)
    {
        var shape = new Geometry(110, 200, 70, 25, Math.PI / 4, "rotated_rectangle");
        Assert.True(shape.Contains(110 - 42, 200 + 42));
        Assert.False(shape.Contains(110 + 42, 200 + 42));
        double imageColumn = (200 * scale + 31 - 31) / scale;
        double imageRow = (110 * scale - 40 + 40) / scale;
        Assert.Equal(shape.Column, imageColumn);
        Assert.Equal(shape.Row, imageRow);
    }

    [Fact]
    public async Task BrowserAndAttachmentBridgeMatchAndExportBothEngines()
    {
        var fixture = Fixture();
        Assert.Equal(fixture.ImageSha256, Contract.Hash(Image));
        var client = Open("e2e");
        var exports = new List<string>();
        try
        {
            await client.Start();
            JsonElement environment = await client.Tool("halcon_get_environment", new { });
            Assert.All(environment.GetProperty("engines").EnumerateArray(), engine =>
                Assert.True(engine.GetProperty("available").GetBoolean(), engine.ToString()));
            var tools = await client.Request("tools/list", new { });
            var workbench = tools.GetProperty("tools").EnumerateArray().Single(t => Get(t, "name") == "halcon_open_workbench");
            Assert.Equal("ui://halcon/workbench.html", Get(workbench.GetProperty("_meta").GetProperty("ui"), "resourceUri"));
            var resource = await client.Request("resources/read", new { uri = "ui://halcon/workbench.html" });
            var html = resource.GetProperty("contents")[0];
            Assert.Equal("text/html;profile=mcp-app", Get(html, "mimeType"));
            Assert.Contains("ui/initialize", Get(html, "text"));

            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new()
            {
                Channel = "msedge", Headless = true
            });
            string[] sources = ["path", "attachment_bridge"];
            foreach (string source in sources)
            {
                string sid;
                string browserUrl;
                string? token = null;
                if (source == "path")
                {
                    sid = Get(await client.Tool("halcon_create_session", new { name = "Clip path" }), "id");
                    var input = await client.Tool("halcon_import_image", new { sessionId = sid, path = Image });
                    Assert.Equal(fixture.ImageSha256, Get(input, "sha256"));
                    browserUrl = Get(await client.Tool("halcon_open_workbench", new { sessionId = sid }), "browser_url");
                }
                else
                {
                    // Exercise the same methods and metadata a Codex attachment viewer uses.
                    var opened = await client.Call("halcon_open_chat_attachment",
                        new { file = new { name = "clip.png", resourceUri = "host-resource://clip" }, previewPolicy = "local_only" });
                    sid = Get(opened.GetProperty("structuredContent"), "session_id");
                    browserUrl = Get(opened.GetProperty("structuredContent"), "browser_url");
                    token = Get(opened.GetProperty("_meta"), "view_token");
                    Assert.Equal("source_unavailable", await client.Error("halcon_ui_import_attachment", new { viewToken = token }));
                    var attachment = await client.Call("halcon_ui_import_attachment", new { viewToken = token },
                        new Dictionary<string, object> { ["openai/resource"] = new { path = Image } });
                    Assert.Equal("attachment", Get(attachment.GetProperty("structuredContent"), "source"));
                    Assert.Equal(fixture.ImageSha256, Get(attachment.GetProperty("structuredContent"), "sha256"));
                }

                var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1460, Height = 1050 } });
                await page.GotoAsync(browserUrl);
                await Expect(page.Locator("#imageMeta")).ToContainTextAsync("830 × 822");
                var session = await client.Tool("halcon_get_session", new { sessionId = sid });
                string imageId = Get(session.GetProperty("images")[0], "id");
                var roi = fixture.Golden;

                await page.Locator("#coordinates summary").ClickAsync();
                await page.Locator("#roiName").FillAsync("Golden-A");
                await page.Locator("#row").FillAsync(N(roi.Row));
                await page.Locator("#column").FillAsync(N(roi.Column));
                await page.Locator("#halfWidth").FillAsync(N(roi.HalfWidth));
                await page.Locator("#halfHeight").FillAsync(N(roi.HalfHeight));
                await page.Locator("#angle").FillAsync(N(roi.Angle * 180 / Math.PI));
                await page.Locator("#saveRoi").ClickAsync();
                await Expect(page.Locator("#roiList")).ToContainTextAsync("Golden-A");
                Assert.Equal("roi_confirmation_required", await client.Error("halcon_start_run",
                    new { sessionId = sid, engine = "hscript", kind = "matching", imageId, templates = new[] { "I1/R1" } }));
                await page.Locator("#complete").ClickAsync();
                await Expect(page.Locator("#status")).ToContainTextAsync("Selection confirmed");

                if (token is not null)
                {
                    Assert.Equal("preview_forbidden", await client.Error("halcon_ui_preview", new { viewToken = token, imageId }));
                    Assert.Equal("forbidden", await client.Error("halcon_ui_action", new
                    {
                        viewToken = new Uri(browserUrl).Fragment[1..], action = "session", payload = new { }
                    }));
                }

                foreach (string engine in new[] { "hscript", "hdev" })
                {
                    var start = await client.Tool("halcon_start_run", new
                    {
                        sessionId = sid, engine, kind = "matching", imageId, templates = new[] { "I1/R1" },
                        shape = new { minScore = .55, maxOverlap = .5, contrast = 30, minContrast = 10, darkThreshold = 95 }
                    });
                    string runId = Get(start, "run_id");
                    var run = await client.WaitForRun(sid, runId);
                    Evaluate(run.Result, fixture);
                    Assert.Equal("not_evaluated", run.Result.Verification);
                    Assert.Equal("I1/R1", run.Input.Templates![0].Code);
                    Assert.Equal(1, run.Input.Templates[0].Revision);
                    var zip = await client.Tool("halcon_export_project", new { sessionId = sid, runId });
                    exports.Add(Get(zip, "path"));
                    Contract.Write(Path.Combine(Evidence, $"{source}-{engine}.json"), new
                    {
                        runId, run.Input.ScriptSha256, engine, source,
                        count = ((JsonElement)run.Result.Data!).GetProperty("detections").GetArrayLength(),
                        fixture.ImageSha256, acceptance = "pass", maximumError = Evaluate(run.Result, fixture)
                    });
                }

                var last = await client.Tool("halcon_get_session", new { sessionId = sid });
                string latestRun = Get(last.GetProperty("runs")[0], "id");
                var presentation = await client.Call("halcon_present_result", new { sessionId = sid, runId = latestRun });
                Assert.Equal(13, presentation.GetProperty("structuredContent").GetProperty("data").GetProperty("detections").GetArrayLength());
                Assert.Equal("ready", Get(presentation.GetProperty("structuredContent"), "delivery_state"));
                Assert.Equal(2, presentation.GetProperty("content").EnumerateArray().Count(part => Get(part, "type") == "resource_link"));
                if (source == "path")
                    Assert.Contains(presentation.GetProperty("content").EnumerateArray(), part => Get(part, "type") == "image");
                await client.Tool("halcon_record_feedback", new { sessionId = sid, runId = latestRun,
                    note = "Check this result in Chat", itemId = "M1D1" });
                await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, $"v2-input-{source}.png"), FullPage = true });
                await page.CloseAsync();
            }
        }
        finally { await client.DisposeAsync(); }

        foreach (string export in exports)
        {
            string directory = Path.Combine(Evidence, "replay-" + Path.GetFileNameWithoutExtension(export));
            ZipFile.ExtractToDirectory(export, directory);
            var result = await RunStandalone(directory);
            Evaluate(result, fixture);
        }
    }

    static string N(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    static double Evaluate(JobResult result, Clip fixture)
    {
        Assert.True(result.State == "completed", result.Message);
        Assert.Equal("matched", result.Algorithm);
        var detections = ((JsonElement)result.Data!).GetProperty("detections").Deserialize<Detection[]>(Contract.Json)!;
        Assert.Equal(fixture.Expected.Length, detections.Length);
        var expected = fixture.Expected.ToList();
        double maximumError = 0;
        foreach (var hit in detections)
        {
            double Distance(Position p) => Math.Sqrt(Math.Pow(p.Row - hit.Row, 2) + Math.Pow(p.Column - hit.Column, 2));
            Position nearest = expected.MinBy(Distance)!;
            maximumError = Math.Max(maximumError, Distance(nearest));
            Assert.InRange(Distance(nearest), 0, fixture.PositionTolerancePixels);
            Assert.NotEmpty(hit.Contours);
            expected.Remove(nearest);
        }
        Assert.Empty(expected);
        return maximumError;
    }

    static async Task<JobResult> RunStandalone(string directory)
    {
        using var worker = Process.Start(new ProcessStartInfo(Path.Combine(directory, "runner", "HalconPlugin.Worker.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            ArgumentList = { "replay", Path.Combine(directory, "project.json") }
        })!;
        var read = worker.StandardOutput.ReadToEndAsync();
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(worker.ExitCode == 0, await read);
        return Contract.Read<JobResult>(Path.Combine(directory, "replay-result.json"));
    }

    [Fact]
    public async Task WorkerStabilityAndRecovery()
    {
        await using var client = Open("stability");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Stability" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        int iterations = int.TryParse(Environment.GetEnvironmentVariable("HALCON_STRESS_RUNS"), out int count) ? count : 2;
        var outputs = new[] { new { name = "image-info.tup", type = "tuple" } };
        foreach (string engine in new[] { "hscript", "hdev" })
        {
            var source = await client.Tool("halcon_get_template", new { name = "stats", engine });
            string script = Get(source, "script");
            string invalid = script.Replace("get_image_size", "this_is_an_invalid_operator");
            var failed = await client.Tool("halcon_start_run", new { sessionId, engine, kind = "script", imageId, script = invalid, outputs });
            Assert.Equal("failed", (await client.WaitForRun(sessionId, Get(failed, "run_id"))).Result.State);

            for (int i = 0; i < iterations; i++)
            {
                var started = await client.Tool("halcon_start_run", new { sessionId, engine, kind = "script", imageId, script, outputs });
                var result = (await client.WaitForRun(sessionId, Get(started, "run_id"))).Result;
                Assert.True(result.State == "completed", result.Message);
                var tuple = ((JsonElement)result.Data!).GetProperty("image-info.tup");
                Assert.Equal(830, tuple[0].GetInt32());
                Assert.Equal(822, tuple[1].GetInt32());
                Assert.Equal("byte", tuple[2].GetString());
            }
            Contract.Write(Path.Combine(Evidence, $"stability-{engine}-{iterations}.json"), new { engine, completed = iterations, recovered = true });
        }
    }
}

