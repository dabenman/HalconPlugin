using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

sealed class McpHarness : IAsyncDisposable
{
    readonly Process process;
    readonly Task<string> diagnostics;
    int nextId;
    readonly SemaphoreSlim requests = new(1, 1);

    public McpHarness(string server, string worker, string folder)
    {
        process = new Process { StartInfo = new(server)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        }};
        process.StartInfo.Environment["HALCON_PLUGIN_WORKER"] = worker;
        process.StartInfo.Environment["HALCON_PLUGIN_DATA"] = folder;
        process.Start();
        diagnostics = process.StandardError.ReadToEndAsync();
    }

    public async Task Start(string clientName = "HALCON integration tests", bool advertiseForm = false)
    {
        var capabilities = new Dictionary<string, object>
        {
            ["extensions"] = new Dictionary<string, object> { ["io.modelcontextprotocol/ui"] = new { } }
        };
        if (advertiseForm) capabilities["elicitation"] = new { form = new { } };
        var result = await Request("initialize", new
        {
            protocolVersion = "2025-11-25",
            capabilities,
            clientInfo = new { name = clientName, version = "1" }
        });
        Assert.Equal("2025-11-25", result.GetProperty("protocolVersion").GetString());
        Assert.True(result.GetProperty("capabilities").GetProperty("extensions").TryGetProperty("io.modelcontextprotocol/ui", out _));
        await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        await process.StandardInput.FlushAsync();
    }

    public async Task<JsonElement> Request(string method, object args)
    {
        await requests.WaitAsync();
        try { return await RequestCore(method, args); }
        finally { requests.Release(); }
    }

    async Task<JsonElement> RequestCore(string method, object args)
    {
        int id = ++nextId;
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = args }));
        await process.StandardInput.FlushAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        while (true)
        {
            string? line = await process.StandardOutput.ReadLineAsync(timeout.Token);
            if (line is null)
                throw new InvalidOperationException("Server exited. " + await diagnostics);
            using var json = JsonDocument.Parse(line);
            var message = json.RootElement;
            if (!message.TryGetProperty("id", out var reply) || reply.ValueKind != JsonValueKind.Number || reply.GetInt32() != id)
                continue;
            Assert.False(message.TryGetProperty("error", out var error), error.ValueKind == JsonValueKind.Undefined ? "" : error.ToString());
            return message.GetProperty("result").Clone();
        }
    }

    public Task<JsonElement> Call(string tool, object args, object? meta = null) =>
        Request("tools/call", new { name = tool, arguments = args, _meta = meta });

    public async Task<JsonElement> Tool(string name, object args)
    {
        var result = await Call(name, args);
        Assert.True(!result.TryGetProperty("isError", out var error) || !error.GetBoolean(), result.ToString());
        return result.GetProperty("structuredContent");
    }

    public async Task<string> Error(string tool, object args)
    {
        var result = await Call(tool, args);
        Assert.True(result.GetProperty("isError").GetBoolean(), result.ToString());
        return result.GetProperty("structuredContent").GetProperty("error").GetString()!;
    }

    public async Task<Run> WaitForRun(string sessionId, string runId)
    {
        for (int i = 0; i < 1800; i++)
        {
            var raw = await Tool("halcon_get_run", new { sessionId, runId });
            var run = raw.Deserialize<Run>(Contract.Json)!;
            if (run.Result.State != "running")
                return run;
            await Task.Delay(100);
        }
        throw new TimeoutException("Run never reached a terminal state.");
    }

    public async ValueTask DisposeAsync()
    {
        if (!process.HasExited)
        {
            process.StandardInput.Close();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8)); }
            catch (TimeoutException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
        }
        process.Dispose();
    }
}

