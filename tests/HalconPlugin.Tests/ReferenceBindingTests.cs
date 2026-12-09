using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task ReferenceImageAndAlgorithmUseAreBoundIndependently()
    {
        await using var client = Open("v2-reference");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Reference from another image" }), "id");
        string source = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        string reference = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var draft = await client.Tool("halcon_propose_roi", new { sessionId, draft = new
        {
            imageId = reference, name = "區域 A", geometry = Fixture().Golden
        } });
        var opened = await client.Call("halcon_open_workbench", new { sessionId });
        await client.Tool("halcon_ui_action", new
        {
            viewToken = Get(opened.GetProperty("_meta"), "view_token"), action = "confirm",
            payload = new[] { new { id = Get(draft, "id"), revision = 1 } }
        });
        foreach (string engine in new[] { "hscript", "hdev" })
        {
            var started = await client.Tool("halcon_start_run", new
            {
                sessionId, engine, kind = "matching", imageId = source, templates = new[] { Get(draft, "id") },
                shape = new { darkThreshold = 95 }
            });
            var run = await client.WaitForRun(sessionId, Get(started, "run_id"));
            Assert.True(run.Result.State == "completed", run.Result.Message);
            Assert.Equal(13, ((JsonElement)run.Result.Data!).GetProperty("detections").GetArrayLength());
            Assert.Equal(reference, run.Input.Templates![0].ImageId);
            Assert.Equal("selection", run.Input.Templates[0].Role);
            Assert.Equal(reference, run.Input.Models![0].ImageId);
        }
    }
}
