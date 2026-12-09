using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task RunRetriesReturnTheSameSnapshotAndRejectChangedArguments()
    {
        await using var client = Open("v3-retry");
        await client.Start();
        string sid = Get(await client.Tool("halcon_create_session", new { name = "Run retries" }), "id");
        var saved = await client.Tool("halcon_save_script", new { sessionId = sid, engine = "hscript", name = "retry.hscript",
            script = "write_tuple (42, 'answer.tup')", userFormatStatement = "Use hscript" });
        var args = new { sessionId = sid, scriptVersionId = Get(saved, "id"), requestId = "interaction/revision/script",
            outputs = new[] { new Output("answer.tup", "tuple") } };
        string id = Get(await client.Tool("halcon_run_script", args), "id");
        Assert.Equal(id, Get(await client.Tool("halcon_run_script", args), "id"));
        Assert.Equal("completed", (await client.WaitForRun(sid, id)).Result.State);
        Assert.Equal(id, Get(await client.Tool("halcon_run_script", args), "id"));
        Assert.Equal("idempotency_conflict", await client.Error("halcon_run_script", new { args.sessionId, args.scriptVersionId,
            args.requestId, args.outputs, parameters = new { changed = true } }));
        Assert.Single((await client.Tool("halcon_get_session", new { sessionId = sid })).GetProperty("runs").EnumerateArray());
    }

    [Fact]
    public async Task DeliveryRejectsAbsolutePathsWithoutExecutingSource()
    {
        await using var client = Open("v3-paths");
        await client.Start();
        string sid = Get(await client.Tool("halcon_create_session", new { name = "Portable paths" }), "id");
        var saved = await client.Tool("halcon_save_script", new { sessionId = sid, engine = "hdev", name = "paths.hdev",
            sourceFormat = "body", userFormatStatement = "Use hdev", script = "read_image (Image, 'C:/unavailable/input.png')" });
        Assert.Equal("nonportable_source", await client.Error("halcon_deliver_script", new { sessionId = sid, scriptVersionId = Get(saved, "id") }));
    }

    [Fact]
    public async Task DesktopToolSchemasHaveExplicitUiPayloadAndParameterTypes()
    {
        await using var client = Open("v3-schema");
        await client.Start();
        var tools = (await client.Request("tools/list", new { })).GetProperty("tools");
        Contract.Write(Path.Combine(Evidence, "v3-tool-schemas.json"), tools);
        foreach (var tool in tools.EnumerateArray())
        {
            var properties = tool.GetProperty("inputSchema").GetProperty("properties");
            foreach (string name in new[] { "payload", "parameters", "defaultParameters" })
                if (properties.TryGetProperty(name, out var property)) Assert.True(property.TryGetProperty("type", out _), tool.ToString());
        }
        Contract.Write(Path.Combine(Evidence, "v3-tool-schemas.json"), tools);
    }

    [Theory]
    [InlineData("hdev")]
    [InlineData("hscript")]
    public async Task PreparedNativeDeliveryMovesAndRunsWithoutSnapshotPreparation(string engine)
    {
        var client = Open("v3-portable-" + engine);
        string zip;
        try
        {
            await client.Start();
            string sid = Get(await client.Tool("halcon_create_session", new { name = "Portable native source" }), "id");
            var image = await client.Tool("halcon_import_image", new { sessionId = sid, path = Image, preview = false });
            Assert.Equal(0, image.GetProperty("preview_width").GetInt32());
            string imageId = Get(image, "id");
            AssertChatPngs(await client.Call("halcon_view_image", new { sessionId = sid, imageId }));
            var source = await client.Tool("halcon_save_script", new { sessionId = sid, engine,
                name = "portable." + engine, sourceFormat = "body", userFormatStatement = "Use " + engine,
                script = "* Native comments must retain their asterisk.\nread_tuple ('input-source.tup', File)\nread_image (Image, File)\nget_image_size (Image, Width, Height)\nread_dict ('parameters.json', [], [], Settings)\nget_dict_tuple (Settings, 'value', Value)\nwrite_tuple ([Width, Height, Value], 'portable-result.tup')" });
            string version = Get(source, "id");
            Assert.Equal("delivery_dependency_missing", await client.Error("halcon_deliver_script", new { sessionId = sid, scriptVersionId = version }));
            var prepared = await client.Tool("halcon_prepare_script", new { sessionId = sid, scriptVersionId = version,
                inputs = new[] { new { name = "source", kind = "image", id = imageId } },
                parameters = new { value = 42 }, outputs = new[] { new { name = "portable-result.tup", type = "tuple" } } });
            var run = await client.WaitForRun(sid, Get(prepared, "id"));
            Assert.Equal("not_executed", run.Result.State);
            var delivery = await client.Tool("halcon_deliver_script", new { sessionId = sid, runId = run.Id });
            Assert.Equal("not_executed", Get(delivery, "execution_state"));
            zip = Get(delivery.GetProperty("files").EnumerateArray().Single(f => Get(f, "name") == "project-files.zip"), "path");
        }
        finally { await client.DisposeAsync(); }
        string moved = Path.Combine(Evidence, "moved-native-" + engine + "-" + Contract.Id());
        ZipFile.ExtractToDirectory(zip, moved);
        Assert.False(File.Exists(Path.Combine(moved, "portable-result.tup")));
        await ExecuteNative(Path.Combine(moved, "portable." + engine));
        Assert.True(File.Exists(Path.Combine(moved, "portable-result.tup")));
        var text = await File.ReadAllTextAsync(Path.Combine(moved, "portable-result.tup"));
        Assert.Contains("830", text); Assert.Contains("822", text); Assert.Contains("42", text);
        Contract.Write(Path.Combine(Evidence, "v3-portable-" + engine + ".json"), new { engine, moved, nativeExecution = true, snapshotPreparation = false });
    }

    static async Task ExecuteNative(string file)
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string runner = Path.Combine(Root, "src/HalconPlugin.Worker/bin", config, "net10.0/HalconPlugin.Worker.exe");
        if (Environment.GetEnvironmentVariable("HALCON_TEST_PACKAGE") is string package)
            runner = Path.Combine(package, "server/win-x64/worker/HalconPlugin.Worker.exe");
        using var process = new Process { StartInfo = new(runner) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Root } };
        process.StartInfo.ArgumentList.Add("native"); process.StartInfo.ArgumentList.Add(file);
        process.Start();
        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        Assert.True(process.ExitCode == 0, await output + await errors);
    }
}
