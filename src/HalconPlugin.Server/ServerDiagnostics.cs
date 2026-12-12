using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace HalconPlugin;

public sealed class ServerDiagnostics
{
    const long MaxLogBytes = 5 * 1024 * 1024;
    readonly object logGate = new();
    long totalRequests;
    long errorCount;
    string? lastSuccessfulRequestUtc;
    object? lastError;

    public string ServerVersion { get; }
    public int Pid { get; }
    public DateTimeOffset StartedUtc { get; }
    public string Transport { get; set; } = "stdio";
    public string LogFilePath { get; }

    public ServerDiagnostics(Store store)
    {
        StartedUtc = DateTimeOffset.UtcNow;
        Pid = Environment.ProcessId;
        ServerVersion = typeof(ServerDiagnostics).Assembly.GetName().Version?.ToString(3) ?? "0.4.0";
        string logsDir = Path.Combine(store.Root, "logs");
        Directory.CreateDirectory(logsDir);
        LogFilePath = Path.Combine(logsDir, "server.log");
        Log("info", "server_start", "HALCON MCP server started.", new { pid = Pid, version = ServerVersion, root = store.Root });
    }

    public double UptimeSeconds => Math.Round((DateTimeOffset.UtcNow - StartedUtc).TotalSeconds, 1);
    public long TotalRequests => Interlocked.Read(ref totalRequests);
    public long ErrorCount => Interlocked.Read(ref errorCount);
    public string? LastSuccessfulRequestUtc => lastSuccessfulRequestUtc;
    public object? LastError => lastError;

    public void RecordSuccess(string toolName, long elapsedMs)
    {
        Interlocked.Increment(ref totalRequests);
        lastSuccessfulRequestUtc = DateTimeOffset.UtcNow.ToString("O");
        if (elapsedMs >= 5000)
            Log("warn", "slow_tool_call", $"Tool '{toolName}' took {elapsedMs} ms.", new { tool = toolName, elapsed_ms = elapsedMs });
    }

    public void RecordError(string toolName, Exception error, long elapsedMs)
    {
        Interlocked.Increment(ref totalRequests);
        Interlocked.Increment(ref errorCount);
        string code = error is PluginException plugin ? plugin.Code : "request_failed";
        var entry = new
        {
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
            tool = toolName,
            code,
            exception_type = error.GetType().Name,
            message = error.Message,
            elapsed_ms = elapsedMs
        };
        lastError = entry;
        Log("error", "tool_error", $"Tool '{toolName}' failed ({code}): {error.Message}", new
        {
            tool = toolName,
            code,
            exception_type = error.GetType().FullName,
            elapsed_ms = elapsedMs,
            stack_trace = error.StackTrace
        });
    }

    public void Log(string level, string eventName, string message, object? details = null)
    {
        try
        {
            string line = JsonSerializer.Serialize(new
            {
                ts = DateTimeOffset.UtcNow.ToString("O"),
                pid = Pid,
                transport = Transport,
                level,
                @event = eventName,
                message,
                details
            }, Contract.Json);

            lock (logGate)
            {
                if (File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length > MaxLogBytes)
                {
                    string backup = LogFilePath + ".1";
                    try { File.Move(LogFilePath, backup, overwrite: true); } catch { }
                }
                File.AppendAllText(LogFilePath, line + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Never let diagnostics logging crash the server or emit to stdout.
        }
    }
}
