using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task EmbeddedInputCommitsOnceAndResumesChatWithRetry()
    {
        await using var client = Open("v2-app");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Provide measurement information" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var opened = await client.Call("halcon_request_interaction", new
        {
            sessionId, question = "請指出需要量測的區域", imageIds = new[] { imageId },
            operations = new[] { "rectangle", "rotated_rectangle", "point", "line", "polygon", "answer" },
            roiPurposes = new[] { "量測區域" }
        });
        string interactionId = Get(opened.GetProperty("structuredContent").GetProperty("interaction"), "id");
        string markup = Get((await client.Request("resources/read", new { uri = "ui://halcon/workbench.html" }))
            .GetProperty("contents")[0], "text");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1420, Height = 970 } });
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
        await page.SetContentAsync("""<iframe id="app" title="HALCON input" sandbox="allow-scripts" style="width:100%;height:930px;border:none"></iframe>""");
        await page.EvaluateAsync("""
            ({markup, opened}) => {
                const frame = document.getElementById("app");
                window.bridgeLog = []; window.messages = []; window.failNextMessage = true;
                addEventListener("message", async ({source, data}) => {
                    if (source !== frame.contentWindow || data?.jsonrpc !== "2.0") return;
                    window.bridgeLog.push(data.method);
                    const reply = result => source.postMessage({jsonrpc:"2.0",id:data.id,result},"*");
                    if (data.method === "ui/initialize") {
                        reply({ protocolVersion:"2026-01-26", hostInfo:{name:"input test host",version:"1"},
                            hostCapabilities:{message:{text:{}},updateModelContext:{text:{}},
                                experimental:{"openai/message":{}}},hostContext:{} });
                    } else if (data.method === "ui/notifications/initialized") {
                        source.postMessage({jsonrpc:"2.0",method:"ui/notifications/tool-result",params:JSON.parse(opened)},"*");
                    } else if (data.method === "tools/call") {
                        reply(JSON.parse(await window.relayHalconTool(data.params.name,JSON.stringify(data.params.arguments))));
                    } else if (data.method === "ui/update-model-context") reply({});
                    else if (data.method === "ui/message") {
                        if (window.failNextMessage) {
                            window.failNextMessage = false;
                            source.postMessage({jsonrpc:"2.0",id:data.id,error:{code:-32000,message:"Transient host failure"}},"*");
                        } else { window.messages.push(data.params); setTimeout(() => reply({}), 180); }
                    }
                });
                frame.srcdoc = markup;
            }
            """, new { markup, opened = opened.GetRawText() });
        var app = page.FrameLocator("#app");
        await Expect(app.Locator("#pixels")).ToHaveAttributeAsync("width", "830");
        await Expect(app.Locator("#question")).ToContainTextAsync("需要量測");
        var scene = app.Locator("#scene");
        var tallCanvas = await scene.EvaluateAsync<int>("scene => scene.clientHeight");
        await page.Locator("#app").EvaluateAsync("frame => frame.style.height = '460px'");
        var shortCanvas = await scene.EvaluateAsync<int>("scene => scene.clientHeight");
        var focusScroll = await scene.EvaluateAsync<int>("""
            async scene => {
                scrollTo(0, 0);
                scene.focus({ preventScroll: true });
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                return scrollY;
            }
            """);
        Assert.True(shortCanvas == tallCanvas && focusScroll == 0,
            $"The host resizing changed the canvas from {tallCanvas}px to {shortCanvas}px; scene focus scrolled {focusScroll}px.");
        await page.Locator("#app").EvaluateAsync("frame => frame.style.height = '930px'");
        await app.GetByRole(AriaRole.Button, new() { Name = "新增 ROI 量測區域" }).ClickAsync();
        var finishRoi = app.Locator("#finishRoi");
        await Expect(finishRoi).ToBeDisabledAsync();
        var pixels = await app.Locator("#pixels").BoundingBoxAsync() ?? throw new InvalidOperationException("No image bounds.");
        await page.Mouse.MoveAsync(pixels.X + pixels.Width * .12f, pixels.Y + pixels.Height * .12f);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(pixels.X + pixels.Width * .24f, pixels.Y + pixels.Height * .24f, new() { Steps = 5 });
        await Expect(app.Locator("#draft .selection-shape")).ToBeVisibleAsync();
        await Expect(app.Locator("#roiActions")).ToBeHiddenAsync();
        await page.Mouse.UpAsync();
        await Expect(finishRoi).ToBeEnabledAsync();
        await Expect(scene).ToHaveAttributeAsync("data-mode", "pan");
        await app.Locator("#coordinates summary").ClickAsync();
        var golden = Fixture().Golden;
        await app.Locator("#row").FillAsync(N(golden.Row));
        await app.Locator("#column").FillAsync(N(golden.Column));
        await app.Locator("#halfWidth").FillAsync(N(golden.HalfWidth));
        await app.Locator("#halfHeight").FillAsync(N(golden.HalfHeight));
        await app.Locator("#angle").FillAsync(N(golden.Angle * 180 / Math.PI));
        await app.Locator("#finishRoi").ClickAsync();
        await Expect(app.Locator("#status")).ToContainTextAsync("確認並送出");
        var pending = await client.Tool("halcon_get_interaction", new { sessionId, interactionId });
        Assert.Equal("pending", Get(pending, "state"));
        Assert.Equal(0, await page.EvaluateAsync<int>("window.bridgeLog.filter(method => method === 'ui/message').length"));
        await app.Locator("#complete").ClickAsync();
        await Expect(app.Locator("#completed")).ToBeVisibleAsync();
        await Expect(app.Locator("#status")).ToContainTextAsync("Transient host failure");
        var completed = await client.Tool("halcon_get_interaction", new { sessionId, interactionId });
        Assert.Equal("completed", Get(completed, "state"));
        var snapshot = completed.GetProperty("selection_snapshots")[0].Deserialize<Roi>(Contract.Json)!;
        Assert.Equal("量測區域", snapshot.Name);
        Assert.Equal("selection", snapshot.Role);
        Assert.True(snapshot.Confirmed);
        await app.Locator("#resume").EvaluateAsync("button => { button.click(); button.click(); }");
        await Expect(app.Locator("#status")).ToContainTextAsync("不用再輸入");
        Assert.Equal(1, await page.EvaluateAsync<int>("window.messages.length"));
        Assert.Equal("active", await page.EvaluateAsync<string>("window.messages[0]._meta['openai/message'].target"));
        var connection = await client.Tool("halcon_get_connection", new { sessionId });
        var host = connection.GetProperty("app_host").GetProperty("app");
        Assert.Equal("input test host", Get(host.GetProperty("host_info"), "name"));
        Assert.Equal("message_acknowledged", Get(host, "continuation"));

        string viewToken = Get(opened.GetProperty("_meta"), "view_token");
        var submission = new
        {
            id = interactionId, revision = 1, submission_id = Get(completed, "submission_id"), state = "completed",
            selections = new[] { new { id = snapshot.Id, revision = snapshot.Revision } }, image_ids = Array.Empty<string>()
        };
        var repeated = await client.Tool("halcon_ui_action", new { viewToken, action = "complete", payload = submission });
        Assert.Equal(2, repeated.GetProperty("revision").GetInt32());
        var task = await client.Tool("halcon_get_task", new { sessionId });
        Assert.Empty(task.GetProperty("task").GetProperty("runs").EnumerateArray());
        await app.Locator("#reopen").ClickAsync();
        await Expect(app.Locator("#inputView")).ToBeVisibleAsync();
        await app.Locator("#cancel").ClickAsync();
        await Expect(app.Locator("#completedTitle")).ToContainTextAsync("已取消");
        Assert.Equal(2, await page.EvaluateAsync<int>("window.messages.length"));
        var cancelled = await client.Tool("halcon_get_interaction", new { sessionId, interactionId });
        Assert.Equal("cancelled", Get(cancelled, "state"));
        await page.ScreenshotAsync(new() { Path = Path.Combine(Evidence, "v2-input-completed.png"), FullPage = true });
        Contract.Write(Path.Combine(Evidence, "v2-app-bridge.json"), new
        {
            committed = true, retryResumed = true, duplicateSubmission = "idempotent", cancellation = true,
            finalRevision = cancelled.GetProperty("revision").GetInt32()
        });
    }
}

