using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task AttachmentEntryUsesTheTaskPreviewDefault()
    {
        await using var client = Open("attachment-preview-default");
        await client.Start();
        var opened = await client.Call("halcon_open_chat_attachment", new
        {
            file = new { name = "clip.png", resourceUri = "host-resource://clip" }
        });
        var task = opened.GetProperty("structuredContent");
        Assert.Equal("preview", Get(task, "preview_policy"));
        string viewToken = Get(opened.GetProperty("_meta"), "view_token");
        var imported = await client.Call("halcon_ui_import_attachment", new { viewToken },
            new Dictionary<string, object> { ["openai/resource"] = new { path = Image } });
        string imageId = Get(imported.GetProperty("structuredContent"), "id");
        var preview = await client.Call("halcon_ui_preview", new { viewToken, imageId });
        Assert.False(preview.TryGetProperty("isError", out var error) && error.GetBoolean(), preview.ToString());
        Assert.Equal("image/png", Get(preview.GetProperty("_meta"), "mime_type"));
    }

    [Fact]
    public async Task OfficialImageNameIsResolvedWithoutShellSearch()
    {
        await using var client = Open("image-resolution");
        await client.Start();
        var result = await client.Tool("halcon_find_image", new { name = "printer_chip_01.png" });
        Assert.Equal("unique", Get(result, "state"));
        string path = Get(result.GetProperty("matches")[0], "path");
        Assert.True(File.Exists(path));
        Assert.Equal("printer_chip_01.png", Path.GetFileName(path));
        Assert.Equal("invalid_name", await client.Error("halcon_find_image", new { name = "../printer_chip_01.png" }));
        var missing = await client.Tool("halcon_find_image", new { name = "not-an-official-image-123456.png" });
        Assert.Equal("not_found", Get(missing, "state"));
    }

    [Fact]
    public async Task SourceArtifactResolvesChatPreviewAndUnknownNamesFail()
    {
        await using var client = Open("preview-source-name");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Preview resolution" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var saved = await client.Tool("halcon_save_script", new
        {
            sessionId, engine = "hdev", name = "outline.hdev", sourceFormat = "body", userFormatStatement = "hdev",
            script = "gen_rectangle1 (Region, 20, 30, 70, 100)\ngen_contour_region_xld (Region, Outline, 'border')\nwrite_object (Outline, 'outline.hobj')"
        });
        var started = await client.Tool("halcon_run_script", new
        {
            sessionId, scriptVersionId = Get(saved, "id"), inputs = new[] { new { name = "source", kind = "image", id = imageId } },
            outputs = new[] { new { name = "outline.hobj", type = "xld", overlayOn = "source" } }
        });
        var run = await client.WaitForRun(sessionId, Get(started, "id"));
        Assert.Equal("completed", run.Result.State);
        var presented = await client.Call("halcon_present_result", new { sessionId, runId = run.Id, previews = new[] { "outline.hobj" } });
        Assert.Contains(presented.GetProperty("content").EnumerateArray(), item => Get(item, "type") == "image");
        Assert.Equal("preview_not_found", await client.Error("halcon_present_result", new
        {
            sessionId, runId = run.Id, previews = new[] { "missing.png" }
        }));
    }

    [Fact]
    public async Task EmptyInteractionImageListUsesImportedImages()
    {
        await using var client = Open("interaction-empty-images");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "ROI input" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var result = await client.Tool("halcon_request_interaction", new
        {
            sessionId, question = "請框選待檢測區域", imageIds = Array.Empty<string>(), operations = new[] { "rectangle" }
        });
        Assert.Equal(imageId, result.GetProperty("interaction").GetProperty("image_ids")[0].GetString());
    }

    [Fact]
    public async Task DrawingQuestionWithoutImageReportsRequiredInput()
    {
        await using var client = Open("interaction-image-required");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Missing input" }), "id");
        Assert.Equal("image_required", await client.Error("halcon_request_interaction", new
        {
            sessionId, question = "請畫檢測區域", operations = new[] { "rectangle" }
        }));
        // Asking the user to provide a new reference image remains valid.
        await client.Tool("halcon_request_interaction", new
        {
            sessionId, question = "請提供參考影像", operations = new[] { "image" }
        });
    }

    [Theory]
    [InlineData("transient")]
    [InlineData("corrupt")]
    [InlineData("early")]
    public async Task EmbeddedImageFailureCanRetryWithoutLeavingChat(string scenario)
    {
        await using var client = Open("interaction-preview-retry");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Retry image" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image, preview = false }), "id");
        var opened = await client.Call("halcon_request_interaction", new
        {
            sessionId, question = "請框選檢測區域", imageIds = new[] { imageId }, operations = new[] { "rectangle" }
        });
        string markup = Get((await client.Request("resources/read", new { uri = "ui://halcon/workbench.html" }))
            .GetProperty("contents")[0], "text");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1200, Height = 920 } });
        await page.ExposeFunctionAsync("relayHalconTool", async (string tool, string payload) =>
        {
            using var json = JsonDocument.Parse(payload);
            return (await client.Call(tool, json.RootElement)).GetRawText();
        });
        await page.RouteAsync("http://localhost/halcon-host", route => route.FulfillAsync(new()
        {
            Status = 200, ContentType = "text/html", Body = "<!doctype html><html><body></body></html>"
        }));
        await page.GotoAsync("http://localhost/halcon-host");
        await page.SetContentAsync("""<iframe id="app" sandbox="allow-scripts" style="width:100%;height:880px"></iframe>""");
        await page.EvaluateAsync("""
            ({markup, opened, scenario}) => {
                const frame = document.getElementById('app');
                window.failPreview = true;
                addEventListener('message', async ({source, data}) => {
                    if (source !== frame.contentWindow || data?.jsonrpc !== '2.0') return;
                    const reply = result => source.postMessage({jsonrpc:'2.0',id:data.id,result},'*');
                    if (data.method === 'ui/initialize') {
                        if (scenario === 'early') source.postMessage({jsonrpc:'2.0',method:'ui/notifications/tool-result',params:JSON.parse(opened)},'*');
                        setTimeout(() => reply({protocolVersion:'2026-01-26',hostInfo:{name:'reliability test',version:'1'},
                            hostCapabilities:{},hostContext:{}}), scenario === 'early' ? 150 : 0);
                    } else if (data.method === 'ui/notifications/initialized' && scenario !== 'early')
                        source.postMessage({jsonrpc:'2.0',method:'ui/notifications/tool-result',params:JSON.parse(opened)},'*');
                    else if (data.method === 'tools/call') {
                        if (data.params.name === 'halcon_ui_preview' && window.failPreview) {
                            window.failPreview = false;
                            reply(scenario === 'corrupt' ? {_meta:{mime_type:'image/png',image:'broken-image'}} :
                                {isError:true,structuredContent:{message:'Transient image failure'}});
                        } else reply(JSON.parse(await window.relayHalconTool(data.params.name,JSON.stringify(data.params.arguments))));
                    }
                });
                frame.srcdoc = markup;
            }
            """, new { markup, opened = opened.GetRawText(), scenario });
        var app = page.FrameLocator("#app");
        if (scenario != "corrupt") await Expect(app.Locator("#status")).ToContainTextAsync("Transient image failure");
        await Expect(app.Locator("#retryImage")).ToBeVisibleAsync(new() { Timeout = 3000 });
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "interaction-preview-error-" + scenario + ".png"), FullPage = true });
        await app.Locator("#retryImage").ClickAsync();
        await Expect(app.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(app.Locator("#empty")).ToBeHiddenAsync();
        await Expect(app.Locator("#retryImage")).ToBeHiddenAsync();
        var connection = await client.Tool("halcon_get_connection", new { sessionId });
        Assert.Equal("reliability test", Get(connection.GetProperty("app_host").GetProperty("app").GetProperty("host_info"), "name"));
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "interaction-preview-" + scenario + ".png"), FullPage = true });
    }

    [Fact]
    public async Task OlderChatContextCannotReplaceTheCurrentImage()
    {
        await using var client = Open("interaction-context-order");
        await client.Start();
        async Task<JsonElement> OpenQuestion(string name, string path)
        {
            string sessionId = Get(await client.Tool("halcon_create_session", new { name }), "id");
            string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path }), "id");
            return await client.Call("halcon_request_interaction", new
            {
                sessionId, question = name, imageIds = new[] { imageId }, operations = new[] { "rectangle" }
            });
        }
        var first = await OpenQuestion("First question", Image);
        var second = await OpenQuestion("Second question", Path.Combine(new HalconInstallation().Examples, "images", "printer_chip", "printer_chip_01.png"));
        string markup = Get((await client.Request("resources/read", new { uri = "ui://halcon/workbench.html" })).GetProperty("contents")[0], "text");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1200, Height = 920 } });
        await page.ExposeFunctionAsync("relayHalconTool", async (string tool, string payload) =>
        {
            using var json = JsonDocument.Parse(payload);
            return (await client.Call(tool, json.RootElement)).GetRawText();
        });
        await page.RouteAsync("http://localhost/halcon-host", route => route.FulfillAsync(new()
        {
            Status = 200, ContentType = "text/html", Body = "<!doctype html><html><body></body></html>"
        }));
        await page.GotoAsync("http://localhost/halcon-host");
        await page.SetContentAsync("""<iframe id="app" sandbox="allow-scripts" style="width:100%;height:880px"></iframe>""");
        await page.EvaluateAsync("""
            ({markup, first, second}) => {
                const frame = document.getElementById('app'), oldToken = JSON.parse(first)._meta.view_token;
                window.showSecond = () => frame.contentWindow.postMessage({jsonrpc:'2.0',method:'ui/notifications/tool-result',params:JSON.parse(second)},'*');
                addEventListener('message', async ({source, data}) => {
                    if (source !== frame.contentWindow || data?.jsonrpc !== '2.0') return;
                    const reply = result => source.postMessage({jsonrpc:'2.0',id:data.id,result},'*');
                    if (data.method === 'ui/initialize') reply({protocolVersion:'2026-01-26',hostInfo:{name:'ordering test',version:'1'},hostCapabilities:{},hostContext:{}});
                    else if (data.method === 'ui/notifications/initialized')
                        source.postMessage({jsonrpc:'2.0',method:'ui/notifications/tool-result',params:JSON.parse(first)},'*');
                    else if (data.method === 'tools/call') {
                        const result = JSON.parse(await window.relayHalconTool(data.params.name,JSON.stringify(data.params.arguments)));
                        if (data.params.arguments.action === 'context' && data.params.arguments.viewToken === oldToken)
                            window.releaseOldContext = () => reply(result);
                        else reply(result);
                    }
                });
                frame.srcdoc = markup;
            }
            """, new { markup, first = first.GetRawText(), second = second.GetRawText() });
        await page.WaitForFunctionAsync("typeof window.releaseOldContext === 'function'");
        await page.EvaluateAsync("window.showSecond()");
        var app = page.FrameLocator("#app");
        await Expect(app.Locator("#pixels")).ToHaveAttributeAsync("width", "1600");
        await page.EvaluateAsync("window.releaseOldContext()");
        await app.Locator("body").EvaluateAsync("""
            async () => {
                let idle = 0;
                for (let i = 0; i < 300 && idle < 3; ++i) {
                    await new Promise(requestAnimationFrame);
                    idle = pending.size === 0 ? idle + 1 : 0;
                }
                if (idle < 3) throw new Error('App requests did not settle');
            }
            """);
        await Expect(app.Locator("#sessionName")).ToHaveTextAsync("Second question");
        await Expect(app.Locator("#pixels")).ToHaveAttributeAsync("width", "1600");
        await Expect(app.Locator("#imageMeta")).ToContainTextAsync("printer_chip_01.png");
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "interaction-current-context.png"), FullPage = true });
    }
}
