using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using HalconPlugin;
using ModelContextProtocol.Extensions.Apps;
using System.Text.Json.Nodes;

bool httpMode = args.Contains("--http", StringComparer.OrdinalIgnoreCase);
int httpPort = 0;
for (int i = 0; i < args.Length - 1; i++)
    if (args[i].Equals("--port", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out int p) && p is >= 1 and <= 65535)
        httpPort = p;
if (httpMode && httpPort == 0) httpPort = 5875;

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(System.Net.IPAddress.Loopback, httpPort);
    options.Limits.MaxRequestBodySize = null;
});
builder.Services.AddControllersWithViews();
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
builder.Services.AddSingleton<Store>();
builder.Services.AddSingleton<ServerDiagnostics>();
builder.Services.AddSingleton<Projects>();
builder.Services.AddSingleton<WorkerClient>();
builder.Services.AddSingleton<Knowledge>();
builder.Services.AddSingleton<Workbench>();
builder.Services.AddSingleton<TaskWorkspace>();
builder.Services.AddSingleton<RunEvaluation>();
builder.Services.AddSingleton<BatchRunner>();
builder.Services.AddSingleton<ScriptAnalysis>();
builder.Services.AddSingleton<DeliveryExtensions>();

// The stdio endpoint can accept calls before Kestrel binds its ephemeral port.
var webReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var mcpBuilder = builder.Services.AddMcpServer(options =>
{
    options.Filters.Request.CallToolFilters.Add(next => async (request, cancellation) =>
    {
        if (request.Params?.Name is "halcon_open_chat_attachment" or "halcon_open_workbench"
            or "halcon_request_interaction" or "halcon_reopen_interaction")
            await webReady.Task.WaitAsync(cancellation);
        return await next(request, cancellation);
    });
    // JsonElement exports as an unconstrained schema. Desktop app discovery requires
    // an explicit JSON type for UI tool properties, even though MCP accepts {}.
    options.Filters.Request.ListToolsFilters.Add(next => async (request, cancellation) =>
    {
        var result = await next(request, cancellation);
        foreach (var tool in result.Tools)
        {
            var schema = JsonNode.Parse(tool.InputSchema.GetRawText())!.AsObject();
            if (schema["properties"] is not JsonObject properties) continue;
            bool changed = false;
            foreach (string name in new[] { "payload", "parameters", "defaultParameters", "baseParameters" })
                if (properties[name] is JsonValue unconstrained && unconstrained.TryGetValue<bool>(out bool any) && any)
                {
                    properties[name] = new JsonObject { ["type"] = "object", ["additionalProperties"] = true };
                    changed = true;
                }
                else if (properties[name] is JsonObject property && property["type"] is null && property["anyOf"] is null)
                {
                    property["type"] = "object";
                    property["additionalProperties"] = true;
                    changed = true;
                }
            static void SetIntBounds(JsonObject props, string propName, int? min, int? max, ref bool dirty)
            {
                if (props[propName] is not JsonObject p) return;
                if (min.HasValue) { p["minimum"] = min.Value; dirty = true; }
                if (max.HasValue) { p["maximum"] = max.Value; dirty = true; }
            }
            if (tool.Name == "halcon_read_knowledge")
            {
                SetIntBounds(properties, "offset", 0, null, ref changed);
                SetIntBounds(properties, "count", 1, 240, ref changed);
            }
            else if (tool.Name == "halcon_search_knowledge")
            {
                SetIntBounds(properties, "limit", 1, 30, ref changed);
            }
            else if (tool.Name == "halcon_search_in_document")
            {
                SetIntBounds(properties, "contextLines", 0, 50, ref changed);
                SetIntBounds(properties, "maxMatches", 1, 50, ref changed);
            }
            else if (tool.Name == "halcon_find_related_examples")
            {
                SetIntBounds(properties, "limit", 1, 30, ref changed);
            }
            else if (tool.Name == "halcon_search_solution_guide")
            {
                SetIntBounds(properties, "limit", 1, 20, ref changed);
            }
            if (changed) tool.InputSchema = JsonSerializer.SerializeToElement(schema);
        }
        return result;
    });
})
    .WithTools<Tools>()
    .WithResources<Tools>()
    .WithMcpApps();

if (httpMode)
    mcpBuilder.WithHttpTransport();
else
    mcpBuilder.WithStdioServerTransport();

var app = builder.Build();
app.Lifetime.ApplicationStarted.Register(() => webReady.TrySetResult());
app.Lifetime.ApplicationStopping.Register(() => webReady.TrySetCanceled());
var diag = app.Services.GetRequiredService<ServerDiagnostics>();
diag.Transport = httpMode ? "http" : "stdio";
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    diag.Log("fatal", "unhandled_exception", e.ExceptionObject?.ToString() ?? "Unknown unhandled exception", new { terminating = e.IsTerminating });
TaskScheduler.UnobservedTaskException += (_, e) =>
    diag.Log("error", "unobserved_task_exception", e.Exception.Message, new { stack_trace = e.Exception.StackTrace });
app.Lifetime.ApplicationStopping.Register(() =>
    diag.Log("info", "server_stopping", "HALCON MCP server stopping.", new { uptime_seconds = diag.UptimeSeconds, total_requests = diag.TotalRequests }));
Workbench.Map(app);
if (httpMode)
{
    app.MapMcp("/mcp");
    Console.Error.WriteLine($"HALCON Plugin MCP Server running in Streamable HTTP mode at http://127.0.0.1:{httpPort}/mcp");
}
await app.RunAsync();
