using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using HalconPlugin;
using ModelContextProtocol.Extensions.Apps;
using System.Text.Json.Nodes;

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(System.Net.IPAddress.Loopback, 0);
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

builder.Services.AddMcpServer(options =>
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
    .WithStdioServerTransport()
    .WithTools<Tools>()
    .WithResources<Tools>()
    .WithMcpApps();

var app = builder.Build();
Workbench.Map(app);
await app.RunAsync();
