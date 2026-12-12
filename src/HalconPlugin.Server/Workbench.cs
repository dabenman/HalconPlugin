using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace HalconPlugin;

public sealed class Workbench(Projects projects, TaskWorkspace tasks, IServer server, IServiceProvider services)
{
    public const string Uri = "ui://halcon/workbench.html";

    readonly ConcurrentDictionary<string, (string Session, DateTimeOffset Expiry, bool Browser, string? Interaction)> capabilities = new();

    public (string Session, string Url, string Token) Link(string session, string? interaction = null)
    {
        projects.Require(session);
        string origin = server.Features.Get<IServerAddressesFeature>()?.Addresses.SingleOrDefault() ??
            throw new PluginException("workbench_unavailable", "The browser workbench has not started.");
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in capabilities.Where(e => e.Value.Expiry < now))
            capabilities.TryRemove(entry.Key, out _);
        string token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        capabilities[token] = (session, now.AddHours(8), false, interaction);
        string browser = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        capabilities[browser] = (session, now.AddHours(8), true, interaction);
        return (session, $"{origin}/workbench#{browser}", token);
    }

    public string Authorize(string? token, bool browser = false)
    {
        if (token is null || !capabilities.TryGetValue(token, out var grant) || grant.Expiry < DateTimeOffset.UtcNow || grant.Browser != browser)
            throw new PluginException("forbidden", "Open a new workbench link from Codex.");
        projects.Require(grant.Session);
        return grant.Session;
    }

    public async Task<string> Render(HttpContext? http = null)
    {
        using var scope = services.CreateScope();
        var context = http ?? new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var accessor = scope.ServiceProvider;
        var engine = accessor.GetRequiredService<IRazorViewEngine>();
        var view = engine.GetView(null, "/Views/Workbench.cshtml", isMainPage: true).View ??
            throw new InvalidOperationException("Workbench Razor view not found.");
        using var text = new StringWriter();
        var action = new ActionContext(context, new RouteData(), new ActionDescriptor());
        var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), action.ModelState);
        var temp = new TempDataDictionary(context, accessor.GetRequiredService<ITempDataProvider>());
        await view.RenderAsync(new ViewContext(action, view, data, temp, text, new HtmlHelperOptions()));
        return text.ToString();
    }

    public object Dispatch(string token, string action, JsonElement payload, bool browser = false)
    {
        string session = Authorize(token, browser);
        string? interactionId = capabilities[token].Interaction;
        var interaction = interactionId is null ? null : tasks.Interaction(session, interactionId);
        if (action == "context")
        {
            var task = projects.View(session);
            if (interaction is not null)
                task = task with { Images = task.Images.Where(i => interaction.ImageIds.Contains(i.Id)).ToArray(),
                    Rois = task.Rois.Where(r => interaction.ImageIds.Contains(r.ImageId)).ToArray() };
            return new { task, interaction };
        }
        if (action == "complete")
        {
            var answer = Read<InteractionAnswer>(payload);
            if (interaction is null || interaction.Id != answer.Id)
                throw new PluginException("forbidden", "This view cannot answer that interaction.");
            return tasks.Complete(session, answer);
        }
        if (action == "host_status")
        {
            tasks.RecordAppHost(session, payload);
            return new { recorded = true };
        }
        if (action == "reopen")
            return interaction is not null ? tasks.Reopen(session, interaction.Id) :
                throw new PluginException("not_found", "This view has no interaction to reopen.");
        if (action == "save_roi" && interaction is not null)
        {
            var edit = Read<RoiEdit>(payload);
            if (interaction.State != "pending" || !interaction.ImageIds.Contains(edit.ImageId) ||
                !interaction.Operations.Contains(edit.Geometry.Shape))
                throw new PluginException("invalid_selection", "This view allows only the selections requested by the current question.");
        }
        if (interaction is not null && action == "confirm")
            throw new PluginException("complete_interaction", "Use Complete to confirm the current answer atomically.");
        if (interaction is not null && action == "delete_roi")
        {
            var revision = Read<RoiRevision>(payload);
            var selection = projects.Selection(session, revision.Id, revision.Revision, confirmed: false);
            if (interaction.State != "pending" || !interaction.ImageIds.Contains(selection.ImageId))
                throw new PluginException("invalid_selection", "This view cannot edit that selection.");
        }
        return action switch
        {
            "session" => projects.View(session),
            "save_roi" => projects.SaveRoi(session, Read<RoiEdit>(payload)),
            "confirm" => projects.Confirm(session, Read<RoiRevision[]>(payload.ValueKind == JsonValueKind.Object ? payload.GetProperty("items") : payload)),
            "delete_roi" => Delete(session, Read<RoiRevision>(payload)),
            "run" => projects.GetRun(session, Read<RunRef>(payload).RunId),
            "feedback" => AddFeedback(session, Read<FeedbackInput>(payload)),
            _ => throw new PluginException("unknown_action", "Unsupported workbench action.")
        };
    }

    public async Task<ImageInfo> Import(string token, string name, Stream stream, CancellationToken cancellation,
        bool browser = false)
    {
        string session = Authorize(token, browser);
        string? interactionId = capabilities[token].Interaction;
        if (interactionId is not null && tasks.Interaction(session, interactionId).State != "pending")
            throw new PluginException("interaction_completed", "Reopen this question before importing another image.");
        var image = await projects.Import(session, name, "workbench", stream, cancellation);
        if (interactionId is not null)
            tasks.OfferImage(session, interactionId, image.Id);
        return image;
    }

    object Delete(string session, RoiRevision reference)
    {
        projects.Delete(session, reference);
        return new { deleted = reference.Id };
    }

    Feedback AddFeedback(string session, FeedbackInput input) =>
        projects.AddFeedback(session, input.RunId, input.Kind, input.DetectionId, input.Area, input.Note);

    static T Read<T>(JsonElement value) => value.Deserialize<T>(Contract.Json) ??
        throw new PluginException("invalid_payload", "This workbench action requires a valid payload.");

    public async Task<object> AppPreview(string session, string image)
    {
        string policy = projects.Require(session).PreviewPolicy;
        if (policy == "local_only")
            throw new PluginException("preview_forbidden", "This session shows images only in the local browser workbench.");
        var info = projects.Image(session, image);
        await projects.EnsurePreview(session, image);
        return new { image = Convert.ToBase64String(await File.ReadAllBytesAsync(projects.Preview(session, image))),
            mime_type = "image/png", info };
    }

    public async Task<object> AppCrop(string session, string image, double row1, double column1, double row2, double column2,
        int maxSide = 1400, CancellationToken cancellation = default)
    {
        string policy = projects.Require(session).PreviewPolicy;
        if (policy == "local_only")
            throw new PluginException("preview_forbidden", "This session shows images only in the local browser workbench.");
        var (info, path) = await projects.CropPatch(session, image, row1, column1, row2, column2, maxSide, false, cancellation);
        return new { image = Convert.ToBase64String(await File.ReadAllBytesAsync(path, cancellation)),
            mime_type = "image/png", info };
    }

    public async Task<object> AppColormap(string session, string image, string map = "turbo",
        double? zMin = null, double? zMax = null, int maxSide = 1600, CancellationToken cancellation = default)
    {
        string policy = projects.Require(session).PreviewPolicy;
        if (policy == "local_only")
            throw new PluginException("preview_forbidden", "This session shows images only in the local browser workbench.");
        var (info, path) = await projects.RenderColormap(session, image, map, zMin, zMax, maxSide, cancellation);
        return new { image = Convert.ToBase64String(await File.ReadAllBytesAsync(path, cancellation)),
            mime_type = "image/png", info };
    }

    public Task<JsonElement> AppLineProfile(string session, string image, double row1, double column1,
        double row2, double column2, int maxSamples = 512, CancellationToken cancellation = default) =>
        projects.LineProfile(session, image, row1, column1, row2, column2, maxSamples, cancellation);

    public async Task<JsonElement> AppPixelPatch(string session, string image, int row, int column, int radius = 16,
        CancellationToken cancellation = default)
    {
        if (projects.Require(session).PreviewPolicy == "local_only")
            throw new PluginException("preview_forbidden", "This session shows images only in the local browser workbench.");
        return await projects.PixelPatch(session, image, row, column, radius, cancellation);
    }

    public static void Map(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (!IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? IPAddress.None) ||
                context.Request.Host.Host != "127.0.0.1")
            {
                context.Response.StatusCode = 403;
                return;
            }
            if (context.Request.Headers.Origin.Count > 0 &&
                context.Request.Headers.Origin.ToString() != $"http://{context.Request.Host}")
            {
                context.Response.StatusCode = 403;
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            try { await next(); }
            catch (PluginException error)
            {
                context.Response.StatusCode = error.Code == "forbidden" ? 403 : error.Code == "not_found" ? 404 : 400;
                await context.Response.WriteAsJsonAsync(new { error = error.Code, message = error.Message }, Contract.Json);
            }
            catch (JsonException error)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { error = "invalid_payload", message = error.Message });
            }
        });

        app.MapGet("/workbench", async (Workbench workbench, HttpContext context) =>
        {
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; img-src 'self' data: blob:; " +
                "script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'";
            return Results.Content(await workbench.Render(context), "text/html; charset=utf-8");
        });
        app.MapGet("/api/preview/{image}", async (string image, HttpContext context, Workbench workbench, Projects projects) =>
        {
            string session = workbench.Authorize(Token(context), browser: true);
            await projects.EnsurePreview(session, image);
            return Results.File(projects.Preview(session, image), "image/png");
        });
        app.MapGet("/api/crop/{image}", async (string image, double row1, double col1, double row2, double col2, int? maxSide,
            HttpContext context, Workbench workbench, Projects projects) =>
        {
            string session = workbench.Authorize(Token(context), browser: true);
            var (info, path) = await projects.CropPatch(session, image, row1, col1, row2, col2, maxSide ?? 1400, false, context.RequestAborted);
            context.Response.Headers["X-Halcon-Crop-Rect"] = $"{info.Row1},{info.Column1},{info.Row2},{info.Column2}";
            return Results.File(path, "image/png");
        });
        app.MapGet("/api/colormap/{image}", async (string image, string? map, double? zmin, double? zmax, int? maxSide,
            HttpContext context, Workbench workbench, Projects projects) =>
        {
            string session = workbench.Authorize(Token(context), browser: true);
            var (_, path) = await projects.RenderColormap(session, image, map ?? "turbo", zmin, zmax, maxSide ?? 1600, context.RequestAborted);
            return Results.File(path, "image/png");
        });
        app.MapGet("/api/line-profile/{image}", async (string image, double row1, double col1, double row2, double col2, int? maxSamples,
            HttpContext context, Workbench workbench, Projects projects) =>
        {
            string session = workbench.Authorize(Token(context), browser: true);
            var data = await projects.LineProfile(session, image, row1, col1, row2, col2, maxSamples ?? 512, context.RequestAborted);
            return Results.Json(data, Contract.Json);
        });
        app.MapGet("/api/pixel/{image}", async (string image, int row, int col, int? radius,
            HttpContext context, Workbench workbench, Projects projects) =>
        {
            string session = workbench.Authorize(Token(context), browser: true);
            var data = await projects.PixelPatch(session, image, row, col, radius ?? 16, context.RequestAborted);
            return Results.Json(data, Contract.Json);
        });
        app.MapPost("/api/action/{action}", (string action, JsonElement body, HttpContext context, Workbench workbench) =>
            Results.Json(workbench.Dispatch(Token(context), action, body, browser: true), Contract.Json));
        app.MapPost("/api/upload", async (string name, HttpContext context, Workbench workbench) =>
            Results.Json(await workbench.Import(Token(context), name, context.Request.Body,
                context.RequestAborted, browser: true), Contract.Json));
    }

    static string Token(HttpContext context) => context.Request.Headers["X-Halcon-View"].ToString();

    sealed record RunRef(string RunId);
    sealed record FeedbackInput(string RunId, string Kind, string? DetectionId, Geometry? Area, string? Note);
}
