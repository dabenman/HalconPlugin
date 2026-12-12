using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace HalconPlugin;

[McpServerToolType]
[McpServerResourceType]
public sealed partial class Tools(Projects projects, WorkerClient worker, Knowledge knowledge, Workbench workbench,
    TaskWorkspace tasks, Store store, ServerDiagnostics diagnostics)
{
    [McpServerTool(Name = "halcon_ping", ReadOnly = true)]
    [Description("Lightweight health check (requires no sessionId). Verifies MCP transport liveliness and returns server version, PID, start time, uptime, and transport mode.")]
    public CallToolResult Ping() => Reply(() => new
    {
        ok = true,
        server_version = diagnostics.ServerVersion,
        pid = diagnostics.Pid,
        started_utc = diagnostics.StartedUtc,
        uptime_seconds = diagnostics.UptimeSeconds,
        transport = diagnostics.Transport,
        now_utc = DateTimeOffset.UtcNow
    });

    [McpServerTool(Name = "halcon_get_server_status", ReadOnly = true)]
    [Description("Detailed MCP server diagnostics (requires no sessionId): server uptime, PID, HALCON runtime presence, knowledge index status, engine readiness, active sessions, request counts, last success, last error, and server log file path.")]
    public CallToolResult ServerStatus() => Reply(() =>
    {
        string? halconVersion = null;
        string engineStatus = "unavailable";
        string? runtimeError = null;
        try
        {
            var install = new HalconInstallation();
            string dll = Path.Combine(install.NativeDirectory, "halcon.dll");
            halconVersion = FileVersionInfo.GetVersionInfo(dll).ProductVersion;
            engineStatus = WorkerClient.HasXlWorker ? "standard_and_xl_present" : "standard_present";
        }
        catch (Exception ex)
        {
            runtimeError = ex.Message;
        }
        int activeSessions = 0;
        try { activeSessions = store.ListAll<Session>("session", 200).Count(s => !s.Closed); } catch { }

        return new
        {
            server_version = diagnostics.ServerVersion,
            pid = diagnostics.Pid,
            started_utc = diagnostics.StartedUtc,
            uptime_seconds = diagnostics.UptimeSeconds,
            transport = diagnostics.Transport,
            halcon_runtime_version = halconVersion,
            engine_status = engineStatus,
            runtime_error = runtimeError,
            knowledge_index_status = knowledge.IndexStatus,
            knowledge_doc_count = knowledge.DocumentCount,
            knowledge_index_error = knowledge.IndexError,
            solution_guide_index_status = knowledge.SolutionGuideIndexStatus,
            solution_guide_page_count = knowledge.SolutionGuidePageCount,
            active_session_count = activeSessions,
            total_requests = diagnostics.TotalRequests,
            error_count = diagnostics.ErrorCount,
            last_successful_request_utc = diagnostics.LastSuccessfulRequestUtc,
            last_error = diagnostics.LastError,
            log_file = diagnostics.LogFilePath
        };
    });

    [McpServerTool(Name = "halcon_get_environment", ReadOnly = true)]
    [Description("Run live HALCON Standard and XL engine probes and report version, license errors, architecture and XL capability.")]
    public Task<CallToolResult> Environment() => Reply(() => worker.EnvironmentReport());

    [McpServerTool(Name = "halcon_search_knowledge", ReadOnly = true)]
    [Description("Search versioned local HALCON operator references, manuals, and official examples. Supports exact operator ranking (snake_case or .NET PascalCase) and optional operatorName/sourceType filtering. limit must be 1–30.")]
    public Task<CallToolResult> Search(string query, CancellationToken cancellationToken, int limit = 5,
        string? operatorName = null, string? sourceType = null) =>
        Reply(() => knowledge.Search(query, limit, cancellationToken, operatorName, sourceType));

    [McpServerTool(Name = "halcon_read_knowledge", ReadOnly = true)]
    [Description("Read a paginated HALCON source (offset >= 0, count 1–240 lines). Returns total_lines, has_more, and next_offset for multi-page reads. If the local host cannot open the skill file, use id=halcon-development or id=halcon-execution.")]
    public Task<CallToolResult> Read(string id, CancellationToken cancellationToken, int offset = 0, int count = 120) =>
        Reply(() => knowledge.Read(id, offset, count, cancellationToken));

    [McpServerTool(Name = "halcon_get_operator_reference", ReadOnly = true)]
    [Description("Read structured sections of a HALCON operator reference (signature, description, parameters, execution, result, predecessors, successors, alternatives, see_also, references, attention, module) or extract a single parameterName block without paginating line by line.")]
    public Task<CallToolResult> OperatorReference(string operatorName, CancellationToken cancellationToken,
        string[]? sections = null, string? parameterName = null) =>
        Reply(() => knowledge.GetOperatorReference(operatorName, sections, parameterName, cancellationToken));

    [McpServerTool(Name = "halcon_search_in_document", ReadOnly = true)]
    [Description("Search inside a specific HALCON operator reference or knowledge document ID for keywords (e.g., least_squares, Greediness) and return matching lines with contextLines (0–50) and maxMatches (1–50).")]
    public Task<CallToolResult> SearchInDocument(string query, CancellationToken cancellationToken,
        string? id = null, string? operatorName = null, int contextLines = 10, int maxMatches = 15) =>
        Reply(() => knowledge.SearchInDocument(id, operatorName, query, contextLines, maxMatches, cancellationToken));

    [McpServerTool(Name = "halcon_find_related_operators", ReadOnly = true)]
    [Description("Extract Possible Predecessors, Possible Successors, Alternatives, See Also, and Module for a HALCON operator (deduplicated snake_case operator names).")]
    public Task<CallToolResult> RelatedOperators(string operatorName, CancellationToken cancellationToken) =>
        Reply(() => knowledge.FindRelatedOperators(operatorName, cancellationToken));

    [McpServerTool(Name = "halcon_find_related_examples", ReadOnly = true)]
    [Description("Find official local HALCON example programs (.hdev/.hdvp/.hscript) using the given operator. limit must be 1–30.")]
    public Task<CallToolResult> RelatedExamples(string operatorName, CancellationToken cancellationToken, int limit = 10) =>
        Reply(() => knowledge.FindRelatedExamples(operatorName, limit, cancellationToken));

    [McpServerTool(Name = "halcon_get_operator_references", ReadOnly = true)]
    [Description("Retrieve literature citations and references for a HALCON operator, clearly distinguishing official_citations from local HALCON HTML/Solution Guides vs. curated_literature_recommendations.")]
    public Task<CallToolResult> OperatorReferences(string operatorName, CancellationToken cancellationToken) =>
        Reply(() => knowledge.GetOperatorReferences(operatorName, cancellationToken));

    [McpServerTool(Name = "halcon_search_solution_guide", ReadOnly = true)]
    [Description("Full-text search across local HALCON Solution Guide PDFs (Matching, 1D/2D Measuring, 3D Vision, Data Codes, Classification, etc.). Lazily indexes PDFs on first call. limit must be 1–20.")]
    public Task<CallToolResult> SearchSolutionGuide(string query, CancellationToken cancellationToken,
        string? guide = null, int limit = 8) =>
        Reply(() => knowledge.SearchSolutionGuide(query, guide, limit, cancellationToken));

    [McpServerTool(Name = "halcon_create_session")]
    [Description("Create a task workspace when development needs files or execution. Preview permits necessary task previews in Chat. Use local_only when the user requires pixels to stay local.")]
    public CallToolResult Create(string name, string previewPolicy = "preview") =>
        Reply(() => projects.Create(name, previewPolicy));

    [McpServerTool(Name = "halcon_find_image", ReadOnly = true)]
    [Description("Resolve an exact image filename in this installation's official HALCON example images, without shell search. Returns unique, ambiguous or not_found and candidate paths. Import the unique result with halcon_import_image; ask the user to choose ambiguous matches or provide a local path when not found. Does not search private folders or choose an image for the user.")]
    public CallToolResult FindImage(string name) => Reply(() =>
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.Contains('/') ||
            name.Contains('\\') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
            throw new PluginException("invalid_name", "Provide an exact image filename, such as printer_chip_01.png. Use halcon_import_image for an explicit full path.");
        string root = Path.Combine(new HalconInstallation().Examples, "images");
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive };
        string[] paths = Directory.Exists(root) ? Directory.EnumerateFiles(root, name, options)
            .Where(path => string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];
        return new { state = paths.Length == 0 ? "not_found" : paths.Length == 1 ? "unique" : "ambiguous",
            matches = paths.Select(path => new { name = Path.GetFileName(path), path, source = "official_halcon_example" }) };
    });

    [McpServerTool(Name = "halcon_import_image")]
    [Description("Stream a copy of the original local image into the task. Use the exact user-supplied or host-exposed path; source=attachment for originals from Chat. preview=false defers display generation for very large images or metadata-only work. Calculation always uses original pixels.")]
    public Task<CallToolResult> Import(string sessionId, CancellationToken cancellationToken,
        string? path = null, string source = "path", bool preview = true) =>
        Reply(async () => await projects.ImportPath(sessionId, path, source, cancellationToken, preview));

    [McpServerTool(Name = "halcon_get_session", ReadOnly = true)]
    [Description("Read images, ROI codes and revision numbers, runs, models and human feedback for the given session.")]
    public CallToolResult Session(string sessionId) => Reply(() => projects.View(sessionId));

    [McpServerTool(Name = "halcon_open_workbench", Title = "HALCON Workbench", ReadOnly = true)]
    [McpAppUi(ResourceUri = Workbench.Uri)]
    [McpMeta("com.google.antigravity/ui", JsonValue = """{"entrypoints":[{"type":"aux_pane","title":"HALCON Workbench"},{"type":"global","title":"HALCON Workbench"}]}""")]
    [Description("Open the HALCON Workbench viewer (renders in Antigravity Side Pane / Global view, or inline on other hosts). Pass sessionId when targeting a specific session; empty arguments open the latest active session and pending interaction.")]
    public CallToolResult Open(string? sessionId = null) => Reply(() =>
    {
        string? targetSession = string.IsNullOrWhiteSpace(sessionId) ? projects.LatestSession()?.Id : sessionId;
        if (string.IsNullOrWhiteSpace(targetSession))
            return Result(new { state = "no_active_session", message = "No active HALCON session yet. Create a session or start a visual inspection task in chat." });
        var latestInteraction = tasks.LatestInteraction(targetSession);
        if (string.IsNullOrWhiteSpace(sessionId) && latestInteraction is not null)
            return OpenInteraction(latestInteraction);
        var link = workbench.Link(targetSession);
        var result = Result(new { session_id = targetSession, browser_url = link.Url, preview_policy = projects.Require(targetSession).PreviewPolicy });
        result.Meta = new JsonObject { ["view_token"] = link.Token };
        return result;
    });

    [McpServerResource(UriTemplate = Workbench.Uri, Name = "HALCON Workbench", MimeType = McpApps.HtmlMimeType)]
    public async Task<ReadResourceResult> Document()
    {
        return new ReadResourceResult
        {
            Contents =
            [
                new TextResourceContents { Uri = Workbench.Uri, MimeType = McpApps.HtmlMimeType, Text = await workbench.Render() }
            ]
        };
    }

    public sealed record AttachmentFile(string Name, string ResourceUri);

    [McpServerTool(Name = "halcon_open_chat_attachment", Title = "Open Attachment in HALCON")]
    [McpAppUi(ResourceUri = Workbench.Uri, Visibility = ["app"])]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"file","extensions":[".png",".jpg",".jpeg",".bmp",".tif",".tiff",".gif",".webp",".jp2",".pnm",".pgm",".ppm",".hobj"]}]}""")]
    [Description("Open an attachment selected by the user in the Codex file viewer. The host grants original-file access only within that view. Necessary task previews are allowed by default; use local_only for an explicit local-only request.")]
    public CallToolResult OpenAttachment(AttachmentFile file, string previewPolicy = "preview") => Reply(() =>
    {
        var session = projects.Create(Path.GetFileNameWithoutExtension(file.Name), previewPolicy);
        return Open(session.Id);
    });

    [McpServerTool(Name = "halcon_ui_import_attachment")]
    [McpAppUi(Visibility = ["app"])]
    [Description("Import the chat attachment granted by the Codex file viewer during this UI call.")]
    public Task<CallToolResult> ImportAttachment(string viewToken, RequestContext<CallToolRequestParams> context,
        CancellationToken cancellationToken) => Reply(async () =>
    {
        string session = workbench.Authorize(viewToken);
        string? path = context.Params?.Meta?["openai/resource"]?["path"]?.GetValue<string>();
        return await projects.ImportPath(session, path, "attachment", cancellationToken);
    });

    [McpServerTool(Name = "halcon_ui_action")]
    [McpAppUi(Visibility = ["app"])]
    [Description("Workbench UI actions. Requires a valid view token issued to the interactive user.")]
    public CallToolResult Action(string viewToken, string action, JsonElement payload) =>
        Reply(() => workbench.Dispatch(viewToken, action, payload));

    [McpServerTool(Name = "halcon_ui_preview", ReadOnly = true)]
    [McpAppUi(Visibility = ["app"])]
    [Description("Returns display pixels to authorized MCP App views only when the session allows previews.")]
    public Task<CallToolResult> Preview(string viewToken, string imageId) => Reply(async () =>
    {
        object content = await workbench.AppPreview(workbench.Authorize(viewToken), imageId);
        return new CallToolResult { Meta = JsonSerializer.SerializeToNode(content, Contract.Json)!.AsObject(),
            Content = [new TextContentBlock { Text = "Preview sent to the workbench." }] };
    });

    [McpServerTool(Name = "halcon_ui_crop", ReadOnly = true)]
    [McpAppUi(Visibility = ["app"])]
    [Description("Returns a 1:1 high-resolution crop tile for Deep-Zoom in authorized MCP App views.")]
    public Task<CallToolResult> UiCrop(string viewToken, string imageId, double row1, double column1, double row2, double column2,
        int maxSide = 1400, CancellationToken cancellationToken = default) => Reply(async () =>
    {
        object content = await workbench.AppCrop(workbench.Authorize(viewToken), imageId, row1, column1, row2, column2, maxSide, cancellationToken);
        return new CallToolResult { Meta = JsonSerializer.SerializeToNode(content, Contract.Json)!.AsObject(),
            Content = [new TextContentBlock { Text = "HD tile sent to the workbench." }] };
    });

    [McpServerTool(Name = "halcon_ui_colormap", ReadOnly = true)]
    [McpAppUi(Visibility = ["app"])]
    [Description("Returns a pseudo-color (gray/jet/turbo) height-map preview for authorized MCP App views.")]
    public Task<CallToolResult> UiColormap(string viewToken, string imageId, string map = "turbo",
        double? zMin = null, double? zMax = null, int maxSide = 1600, CancellationToken cancellationToken = default) => Reply(async () =>
    {
        object content = await workbench.AppColormap(workbench.Authorize(viewToken), imageId, map, zMin, zMax, maxSide, cancellationToken);
        return new CallToolResult { Meta = JsonSerializer.SerializeToNode(content, Contract.Json)!.AsObject(),
            Content = [new TextContentBlock { Text = "Colormap preview sent to the workbench." }] };
    });

    [McpServerTool(Name = "halcon_ui_line_profile", ReadOnly = true)]
    [McpAppUi(Visibility = ["app"])]
    [Description("Returns 1D gray-value profile samples along a line for authorized MCP App views.")]
    public Task<CallToolResult> UiLineProfile(string viewToken, string imageId, double row1, double column1, double row2, double column2,
        int maxSamples = 512, CancellationToken cancellationToken = default) => Reply(async () =>
        (object)await workbench.AppLineProfile(workbench.Authorize(viewToken), imageId, row1, column1, row2, column2, maxSamples, cancellationToken));

    [McpServerTool(Name = "halcon_ui_pixel", ReadOnly = true)]
    [McpAppUi(Visibility = ["app"])]
    [Description("Returns exact native multi-channel pixel values around (row, column) for authorized MCP App views.")]
    public Task<CallToolResult> UiPixelPatch(string viewToken, string imageId, int row, int column, int radius = 16,
        CancellationToken cancellationToken = default) => Reply(async () =>
        (object)await workbench.AppPixelPatch(workbench.Authorize(viewToken), imageId, row, column, radius, cancellationToken));

    [McpServerTool(Name = "halcon_ui_upload")]
    [McpAppUi(Visibility = ["app"])]
    [Description("Import original file bytes manually selected in the MCP App workbench.")]
    public Task<CallToolResult> Upload(string viewToken, string name, string base64, CancellationToken cancellationToken) =>
        Reply(async () =>
        {
            using var stream = new MemoryStream(Convert.FromBase64String(base64), writable: false);
            return await workbench.Import(viewToken, name, stream, cancellationToken);
        });

    [McpServerTool(Name = "halcon_propose_roi")]
    [Description("Save an AI-proposed draft ROI. Only the user can confirm the revision via the workbench.")]
    public CallToolResult Propose(string sessionId, RoiEdit draft) => Reply(() => projects.SaveRoi(sessionId, draft));

    [McpServerTool(Name = "halcon_get_template", ReadOnly = true)]
    [Description("Read the matching, stats, probe or parameterized template in native hscript or hdev format.")]
    public CallToolResult Template(string name, string engine) => Reply(() => new { name, engine, script = Projects.Template(name, engine) });

    [McpServerTool(Name = "halcon_start_run")]
    [Description("Run a trusted local native HALCON script. Choose matching or script, and hscript or hdev. variant defaults to 'auto' (switches to HALCON XL automatically for >32768 px images on HDevelop; pass 'xl' or 'standard' to force). Matching accepts exact confirmed ROI references and defaults to the bundled script. Leave search empty for the full original image.")]
    public CallToolResult Start(string sessionId, string engine, string kind, string? imageId = null,
        string? script = null, string[]? templates = null, string[]? search = null, string[]? exclude = null,
        ShapeOptions? shape = null, Output[]? outputs = null, JsonElement? parameters = null,
        ScriptDependency[]? dependencies = null, int timeoutSeconds = 120, string variant = "auto") => Reply(() =>
    {
        var run = projects.Start(sessionId, imageId, engine, kind, script, templates, search, exclude, shape,
            outputs, parameters, dependencies, timeoutSeconds, variant: variant);
        return new { run_id = run.Id, state = run.Result.State, variant = run.Input.Variant, input = run.Input };
    });

    [McpServerTool(Name = "halcon_get_run", ReadOnly = true)]
    [Description("Inspect execution, verification and artifacts. When the final run is complete, call halcon_present_result to return the preview, native script and portable ZIP in Chat.")]
    public CallToolResult Run(string sessionId, string runId) => Reply(() => projects.GetRun(sessionId, runId));

    [McpServerTool(Name = "halcon_cancel_run")]
    [Description("Request cancellation of the named run. Check halcon_get_run for the terminal state.")]
    public CallToolResult Cancel(string sessionId, string runId) => Reply(() => projects.Cancel(sessionId, runId));

    [McpServerTool(Name = "halcon_get_artifact", ReadOnly = true)]
    [Description("Read metadata for a declared artifact, or get an explicitly permitted image preview. Binary images are withheld by default.")]
    public async Task<CallToolResult> Artifact(string sessionId, string runId, string name, bool includeImage = false)
    {
        return await Reply(async () =>
        {
            var (artifact, path) = projects.GetArtifact(sessionId, runId, name);
            if (!includeImage)
                return Result(artifact);
            if (artifact.Kind != "image" || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                projects.Require(sessionId).PreviewPolicy != "full_preview")
                throw new PluginException("preview_forbidden", "Only a declared PNG from a full_preview session can be returned to the model.");
            var bytes = await File.ReadAllBytesAsync(path);
            if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10 }))
                throw new PluginException("invalid_image", "The artifact is not a PNG image.");
            var result = Result(artifact);
            result.Content.Add(ImageContentBlock.FromBytes(bytes, "image/png"));
            return result;
        });
    }

    [McpServerTool(Name = "halcon_export_project")]
    [Description("Export a completed run and its original inputs, native script, models and standalone runner into a local zip.")]
    public CallToolResult Export(string sessionId, string runId) => Reply(() => projects.Export(sessionId, runId));

    [McpServerTool(Name = "halcon_close_session")]
    [Description("Close a session and cancel its current run. Exported and historical files remain on disk for traceability.")]
    public CallToolResult Close(string sessionId) => Reply(() =>
    {
        projects.Close(sessionId);
        return new { closed = sessionId };
    });

    CallToolResult Reply(Func<object> call, [CallerMemberName] string caller = "")
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var res = Result(call());
            diagnostics.RecordSuccess(caller, sw.ElapsedMilliseconds);
            return res;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            diagnostics.RecordError(caller, error, sw.ElapsedMilliseconds);
            return Failure(error);
        }
    }

    async Task<CallToolResult> Reply(Func<Task<object>> call, [CallerMemberName] string caller = "")
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var res = Result(await call());
            diagnostics.RecordSuccess(caller, sw.ElapsedMilliseconds);
            return res;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            diagnostics.RecordError(caller, error, sw.ElapsedMilliseconds);
            return Failure(error);
        }
    }

    static CallToolResult Failure(Exception error)
    {
        var result = Result(new { error = error is PluginException plugin ? plugin.Code : "request_failed",
            message = error.Message });
        result.IsError = true;
        return result;
    }

    static CallToolResult Result(object value)
    {
        if (value is CallToolResult result)
            return result;
        var json = JsonSerializer.SerializeToElement(value, Contract.Json);
        return new CallToolResult { Content = [new TextContentBlock { Text = json.GetRawText() }], StructuredContent = json };
    }
}
