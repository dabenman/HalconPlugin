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
builder.Services.AddSingleton<Projects>();
builder.Services.AddSingleton<WorkerClient>();
builder.Services.AddSingleton<Knowledge>();
builder.Services.AddSingleton<Workbench>();
builder.Services.AddSingleton<TaskWorkspace>();
builder.Services.AddSingleton<RunEvaluation>();
builder.Services.AddSingleton<BatchRunner>();
builder.Services.AddSingleton<ScriptAnalysis>();
builder.Services.AddSingleton<DeliveryExtensions>();

var mcpBuilder = builder.Services.AddMcpServer(options =>
{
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
Workbench.Map(app);
if (httpMode)
{
    app.MapMcp("/mcp");
    Console.Error.WriteLine($"HALCON Plugin MCP Server running in Streamable HTTP mode at http://127.0.0.1:{httpPort}/mcp");
}
await app.RunAsync();
