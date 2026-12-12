using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace HalconPlugin;

public sealed partial class Tools
{
    [McpServerTool(Name = "halcon_get_connection", ReadOnly = true)]
    [Description("Report the actual connected MCP client and latest MCP App host handshake for this task. A missing App handshake means embedded UI has not connected. Advertised capabilities alone do not prove Chat continuation.")]
    public CallToolResult Connection(string sessionId, McpServer server) =>
        Reply(() => new { client = server.ClientInfo, capabilities = server.ClientCapabilities, app_host = tasks.AppHost(sessionId) });

    [McpServerTool(Name = "halcon_get_task", ReadOnly = true)]
    [Description("Read task notes, inputs, script format, interaction answers, runs and existing script/ZIP deliveries. After ROI submission, resume the original task through delivery.")]
    public CallToolResult TaskState(string sessionId) => Reply(() => tasks.View(sessionId));

    [McpServerTool(Name = "halcon_remember_task")]
    [Description("Save a concise task summary, confirmed facts and unresolved questions so later turns can continue without repeating questions.")]
    public CallToolResult Remember(string sessionId, string summary, string[] facts, string[] openQuestions, int? revision = null) =>
        Reply(() => tasks.Remember(sessionId, summary, facts, openQuestions, revision));

    [McpServerTool(Name = "halcon_import_file")]
    [Description("Copy an explicitly supplied local dependency, model or data file into this task. For images use halcon_import_image to preserve metadata and display previews.")]
    public CallToolResult ImportFile(string sessionId, string path, string kind = "file") =>
        Reply(() => tasks.ImportFile(sessionId, path, kind));

    [McpServerTool(Name = "halcon_save_script")]
    [Description("Save source after the USER chose HScript or HDevelop. sourceFormat=body accepts HALCON statements and serializes native HDevelop XML in .NET; native preserves a complete original file. Pass defaultParameters (JSON object) matching the script's top-of-script tunable defaults so parameters.json is populated automatically on runs and deliveries. No default language. Quote an explicit choice in userFormatStatement, otherwise ask first. Saving does not execute.")]
    public CallToolResult SaveScript(string sessionId, string engine, string name, string script, SourceFile[]? dependencies = null,
        string? userFormatStatement = null, string sourceFormat = "native", JsonElement? defaultParameters = null) =>
        Reply(() => tasks.SaveScript(sessionId, engine, name, script, dependencies, userFormatStatement, sourceFormat, defaultParameters));

    [McpServerTool(Name = "halcon_choose_script_format")]
    [Description("Record a format the user explicitly selected by passing engine (hdev/hscript) and their exact userFormatStatement. Without these, reuse a saved choice or ask the user. In Codex, ask_in_chat means show the host's request_user_input_async choice card when available, then wait for the answer before opening the ROI App.")]
    public async Task<CallToolResult> ChooseScriptFormat(McpServer server, string sessionId, CancellationToken cancellationToken,
        string? engine = null, string? userFormatStatement = null)
    {
        return await Reply(async () =>
        {
            projects.Require(sessionId);
            if (engine is not null || userFormatStatement is not null)
            {
                if (engine is null || string.IsNullOrWhiteSpace(userFormatStatement))
                    throw new PluginException("script_format_required", "Supply both the chosen engine and the user's exact statement.");
                return Result(tasks.ChooseFormat(sessionId, engine, userFormatStatement));
            }
            if (tasks.ScriptFormatFor(sessionId) is { } saved)
                return Result(saved);
            const string question = "最後要交付哪一種 HALCON 腳本？";
            string[] choices = ["HDevelop（.hdev）", "HScript（.hscript）"];
            // Codex has a Chat-native question card. Its MCP form path may return
            // decline immediately without ever displaying a choice to the user.
            if (server.ClientInfo?.Name == "codex-mcp-client")
                return Result(new { state = "ask_in_chat", question, choices, preferred_channel = "request_user_input_async" });
            var result = await AskQuestion(server, question, choices, cancellationToken);
            if (result.StructuredContent is JsonElement answer && answer.TryGetProperty("action", out var action) &&
                action.GetString() == "accept" && answer.TryGetProperty("content", out var content) &&
                content.TryGetProperty("answer", out var selected))
            {
                string text = selected.GetString()!;
                if (text == choices[0] || text == choices[1])
                    return Result(tasks.ChooseFormat(sessionId, text == choices[0] ? "hdev" : "hscript", text!, "native_form"));
            }
            return result;
        });
    }

    [McpServerTool(Name = "halcon_read_script", ReadOnly = true)]
    [Description("Read an exact saved native script version and its dependency source.")]
    public CallToolResult ReadScript(string sessionId, string scriptVersionId) => Reply(() => tasks.ReadScript(sessionId, scriptVersionId));

    [McpServerTool(Name = "halcon_run_script")]
    [Description("Execute a saved native script with multiple named images/files/artifacts and confirmed selections. inputs.tup and binding-<name>.tup expose file names and selection geometry. variant defaults to 'auto' (switches to HALCON XL automatically for >32768 px images or XL coordinate overflow on HDevelop; pass 'xl' or 'standard' to force). Read the execution guide. The run uses immutable snapshots.")]
    public CallToolResult RunScript(string sessionId, string scriptVersionId, Output[] outputs,
        InputBinding[]? inputs = null, SelectionUse[]? selections = null, JsonElement? parameters = null, int timeoutSeconds = 120,
        string? requestId = null, string variant = "auto") =>
        Reply(() => tasks.Run(sessionId, scriptVersionId, inputs, selections, parameters, outputs, timeoutSeconds, requestId: requestId, variant: variant));

    [McpServerTool(Name = "halcon_prepare_script")]
    [Description("Prepare all relative input files, parameters and confirmed selections for a saved script WITHOUT executing its source. Poll halcon_get_run until not_executed, then deliver by runId. The delivered directory is portable and does not require the plugin service.")]
    public CallToolResult PrepareScript(string sessionId, string scriptVersionId, Output[] outputs,
        InputBinding[]? inputs = null, SelectionUse[]? selections = null, JsonElement? parameters = null, string? requestId = null,
        string variant = "auto") =>
        Reply(() => tasks.Run(sessionId, scriptVersionId, inputs, selections, parameters, outputs, 120, prepareOnly: true, requestId: requestId, variant: variant));

    [McpServerTool(Name = "halcon_tune_parameters")]
    [Description("Fixed-script parameter tuning mode: rerun the exact same saved script version, inputs, confirmed selections, and outputs from a previous run with updated parameters.json values (zero script source edits). Merges parameters onto the base run's parameters unless replaceAll=true. Inherits the base run's Standard/XL variant unless variant is explicitly passed. Poll halcon_get_run until completion.")]
    public CallToolResult TuneParameters(string sessionId, string baseRunId, JsonElement parameters,
        bool replaceAll = false, int timeoutSeconds = 120, string? requestId = null, string? variant = null) =>
        Reply(() =>
        {
            var run = tasks.TuneParameters(sessionId, baseRunId, parameters, replaceAll, timeoutSeconds, requestId, variant);
            return new
            {
                id = run.Id,
                session_id = run.SessionId,
                created = run.Created,
                base_run_id = baseRunId,
                fixed_script_version_id = run.Input.ScriptVersionId,
                fixed_script_sha256 = run.Input.ScriptSha256,
                variant = run.Input.Variant,
                merged_parameters = run.Input.Parameters,
                input = run.Input,
                result = run.Result
            };
        });

    [McpServerTool(Name = "halcon_evaluate_run")]
    [Description("Evaluate a completed run against explicit numeric checks and optionally one-to-one reference positions from an imported JSON asset. Stores separate verification evidence without changing native output coordinates. Reference JSON must contain an expected array of row/column objects.")]
    public CallToolResult EvaluateRun(string sessionId, string runId, NumericCheck[] checks,
        PositionCheck? positions, RunEvaluation evaluation) => Reply(() => evaluation.Evaluate(sessionId, runId, checks, positions));

    [McpServerTool(Name = "halcon_run_batch")]
    [Description("Run a saved native script across a batch of OK/NG (or unlabeled) images, returning a Confusion Matrix (TP/TN/FP/FN, accuracy, precision, recall, F1, overkill_rate, escape_rate), latency stats (avg/p95/max ms), per-image run_ids, and worst_cases (FN/FP) ready to open in uiMode='review'. metricOutput can be a declared numeric tuple output or a region/xld output (counted via _objects).")]
    public Task<CallToolResult> RunBatch(string sessionId, string scriptVersionId, string imageInputName,
        BatchItem[] items, Output[] outputs, string metricOutput, BatchRunner batchRunner,
        double ngThreshold = 1, string ngDirection = "gte", InputBinding[]? extraInputs = null,
        SelectionUse[]? selections = null, JsonElement? parameters = null, int timeoutSeconds = 120,
        int maxParallelism = 2, string variant = "auto", CancellationToken cancellationToken = default) =>
        Reply(async () => (object)await batchRunner.RunBatch(sessionId, scriptVersionId, imageInputName, items, outputs,
            metricOutput, ngThreshold, ngDirection, extraInputs, selections, parameters, timeoutSeconds, maxParallelism,
            variant, cancellationToken));

    [McpServerTool(Name = "halcon_sweep_parameters")]
    [Description("Fixed-script parameter grid sweep across an OK/NG dataset: evaluates every Cartesian combination of axes without editing script source, computes the Confusion Matrix and latency per candidate, identifies the Pareto frontier (zero escapes -> low overkill -> low latency) and robust plateau neighbors, and recommends the most stable operating point.")]
    public Task<CallToolResult> SweepParameters(string sessionId, string scriptVersionId, string imageInputName,
        BatchItem[] items, Output[] outputs, string metricOutput, ParameterSweepAxis[] axes, BatchRunner batchRunner,
        double ngThreshold = 1, string ngDirection = "gte", InputBinding[]? extraInputs = null,
        SelectionUse[]? selections = null, JsonElement? baseParameters = null, int timeoutSeconds = 120,
        int maxParallelism = 2, int maxCombinations = 36, string variant = "auto", CancellationToken cancellationToken = default) =>
        Reply(async () => (object)await batchRunner.SweepParameters(sessionId, scriptVersionId, imageInputName, items, outputs,
            metricOutput, axes, ngThreshold, ngDirection, extraInputs, selections, baseParameters, timeoutSeconds,
            maxParallelism, maxCombinations, variant, cancellationToken));

    [McpServerTool(Name = "halcon_list_ui_modes", ReadOnly = true)]
    [Description("List all registered interactive UI modes (single, filmstrip, split, pairs, stack, and future modes) with guidance on when the AI should choose each mode for halcon_request_interaction.")]
    public CallToolResult ListUiModes() => Reply(() => new { modes = UiModeRegistry.All });

    [McpServerTool(Name = "halcon_request_interaction", Title = "Provide Visual Input")]
    [McpAppUi(ResourceUri = Workbench.Uri)]
    [McpMeta("com.google.antigravity/ui", JsonValue = """{"entrypoints":[{"type":"aux_pane","title":"HALCON Visual Input"}]}""")]
    [Description("Open the embedded image/ROI editor (auto-opens in Antigravity Side Pane; renders inline/fullscreen on Codex & Claude). Always pass sessionId and question when starting a new interaction. Choose uiMode to match the task (single, filmstrip, split, pairs, stack, review; call halcon_list_ui_modes to inspect all registered modes). For uiMode='review', pass reviewRunId (auto-loads detected region/xld bounding boxes) or explicit reviewBoxes so the user can click boxes to mark false positives and draw new boxes for missed defects. Resolve script format first when needed. Supply imported image IDs and allowed operations; one roiPurposes entry per required ROI, and optional roiPurposeImageIds (parallel to roiPurposes) so clicking each ROI slot automatically switches focus to its target image. After opening, end the setup turn and wait for the App's submission message. Read roi_assignments, pairs, or review_feedback on the next turn.")]
    public CallToolResult RequestInteraction(string? sessionId = null, string? question = null, string[]? imageIds = null,
        string[]? operations = null, string[]? roiPurposes = null, string? uiMode = null,
        string? referenceImageId = null, bool? sharedRoi = null, int? minPairs = null, string[]? layerLabels = null,
        string[]? roiPurposeImageIds = null, string? reviewRunId = null, ReviewBox[]? reviewBoxes = null) =>
        Reply(() =>
        {
            if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(question))
            {
                var latest = tasks.LatestInteraction(sessionId);
                if (latest is not null)
                    return OpenInteraction(latest);
                var latestSession = string.IsNullOrWhiteSpace(sessionId) ? projects.LatestSession() : projects.Require(sessionId);
                if (latestSession is not null)
                    return Open(latestSession.Id);
                return Result(new { state = "no_active_interaction", message = "No active visual interaction yet. Start an inspection task in chat to open the editor here." });
            }
            return OpenInteraction(tasks.Request(sessionId, question, imageIds, operations, roiPurposes, uiMode,
                new UiModeOptions(referenceImageId, sharedRoi ?? (uiMode == "stack"), minPairs, layerLabels, roiPurposeImageIds,
                    reviewRunId, reviewBoxes)));
        });

    [McpServerTool(Name = "halcon_get_interaction", ReadOnly = true)]
    [Description("Read a pending, completed or cancelled visual question and its submitted selection/image references. Resume from its answer.")]
    public CallToolResult ReadInteraction(string sessionId, string interactionId) =>
        Reply(() => tasks.Interaction(sessionId, interactionId));

    [McpServerTool(Name = "halcon_reopen_interaction", Title = "Edit Visual Input")]
    [McpAppUi(ResourceUri = Workbench.Uri)]
    [McpMeta("com.google.antigravity/ui", JsonValue = """{"entrypoints":[{"type":"aux_pane","title":"HALCON Edit Visual Input"}]}""")]
    [Description("Reopen a previous visual question to revise the input, retaining its earlier task history.")]
    public CallToolResult ReopenInteraction(string? sessionId = null, string? interactionId = null) =>
        Reply(() =>
        {
            if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(interactionId))
            {
                var latest = tasks.LatestInteraction(sessionId);
                return latest is not null ? OpenInteraction(latest) : Open(sessionId);
            }
            return OpenInteraction(tasks.Reopen(sessionId, interactionId));
        });

    CallToolResult OpenInteraction(Interaction request)
    {
        var link = workbench.Link(request.SessionId, request.Id);
        var result = Result(new { session_id = request.SessionId, interaction = request,
            images = request.ImageIds.Select(id => projects.Image(request.SessionId, id)).ToArray(),
            next_action = "End the setup turn now. The user's Confirm and Send action can start the next Chat turn. Read halcon_get_interaction on that turn, or after a manual follow-up if automatic send failed. If the App does not appear, inspect halcon_get_connection and reopen this interaction.",
            browser_url = link.Url, preview_policy = projects.Require(request.SessionId).PreviewPolicy });
        result.Meta = new JsonObject { ["view_token"] = link.Token, ["interaction_id"] = request.Id };
        return result;
    }

    [McpServerTool(Name = "halcon_ask_question")]
    [Description("Ask a concise choice question through native MCP elicitation when supported. If unsupported, returns the same question and choices for the agent to ask in Chat.")]
    public async Task<CallToolResult> AskQuestion(McpServer server, string question, string[] choices,
        CancellationToken cancellationToken)
    {
        if (choices.Length is < 2 or > 8 || choices.Any(string.IsNullOrWhiteSpace))
            return Failure(new PluginException("invalid_choices", "Provide two to eight meaningful choices."));
        if (server.ClientCapabilities?.Elicitation?.Form is null)
            return Result(new { state = "ask_in_chat", question, choices });
        try
        {
            var answer = await server.ElicitAsync(new ElicitRequestParams
            {
                Mode = "form", Message = question,
                RequestedSchema = new ElicitRequestParams.RequestSchema
                {
                    Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>
                    {
                        ["answer"] = new ElicitRequestParams.UntitledSingleSelectEnumSchema
                        { Enum = choices.ToList(), Title = question }
                    },
                    Required = ["answer"]
                }
            }, cancellationToken);
            return Result(answer);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return Result(new { state = "ask_in_chat", question, choices, reason = error.Message });
        }
    }

    [McpServerTool(Name = "halcon_view_image", ReadOnly = true)]
    [Description("View an original task image through a display-only PNG preview. Returns dimensions and provenance. The original pixels remain the calculation input. Respects local_only.")]
    public async Task<CallToolResult> ViewImage(string sessionId, string imageId)
    {
        return await Reply(async () =>
        {
            if (projects.Require(sessionId).PreviewPolicy == "local_only")
                throw new PluginException("preview_forbidden", "This task permits images only in the local browser.");
            await projects.EnsurePreview(sessionId, imageId);
            var result = Result(projects.Image(sessionId, imageId));
            result.Content.Add(ImageContentBlock.FromBytes(
                await File.ReadAllBytesAsync(projects.Preview(sessionId, imageId)), "image/png"));
            return result;
        });
    }

    [McpServerTool(Name = "halcon_crop_patch", ReadOnly = true)]
    [Description("Extract a 1:1 native-resolution PNG crop (plus min/max/mean/std gray stats) from an original task image without downscaling small defects. Ideal for inspecting tiny defects on large (4K/16K/32K+ XL) images or verifying suspect bounding boxes before judging FP/FN. Respects local_only.")]
    public async Task<CallToolResult> CropPatch(string sessionId, string imageId,
        double row1, double column1, double row2, double column2,
        int maxSide = 1600, bool enhanceContrast = false, CancellationToken cancellationToken = default)
    {
        return await Reply(async () =>
        {
            if (projects.Require(sessionId).PreviewPolicy == "local_only")
                throw new PluginException("preview_forbidden", "This task permits images only in the local browser.");
            var (info, path) = await projects.CropPatch(sessionId, imageId, row1, column1, row2, column2, maxSide, enhanceContrast, cancellationToken);
            var result = Result(info);
            result.Content.Add(ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(path, cancellationToken), "image/png"));
            return result;
        });
    }

    [McpServerTool(Name = "halcon_line_profile", ReadOnly = true)]
    [Description("Sample a 1D gray-value intensity cross-section along (row1, column1) -> (row2, column2) on an original task image, returning min/max/mean/std, contrast, SNR, and profile samples so AI can choose exact thresholds or filter parameters.")]
    public Task<CallToolResult> LineProfile(string sessionId, string imageId,
        double row1, double column1, double row2, double column2, int maxSamples = 512,
        CancellationToken cancellationToken = default) =>
        Reply(async () => (object)await projects.LineProfile(sessionId, imageId, row1, column1, row2, column2, maxSamples, cancellationToken));

    [McpServerTool(Name = "halcon_render_colormap", ReadOnly = true)]
    [Description("Render a pseudo-color (turbo, jet, or gray) PNG preview for a 16-bit/float 3D height map or single-channel image with optional zMin/zMax clamping. Respects local_only.")]
    public async Task<CallToolResult> RenderColormap(string sessionId, string imageId, string map = "turbo",
        double? zMin = null, double? zMax = null, int maxSide = 1600, CancellationToken cancellationToken = default)
    {
        return await Reply(async () =>
        {
            if (projects.Require(sessionId).PreviewPolicy == "local_only")
                throw new PluginException("preview_forbidden", "This task permits images only in the local browser.");
            var (info, path) = await projects.RenderColormap(sessionId, imageId, map, zMin, zMax, maxSide, cancellationToken);
            var result = Result(info);
            result.Content.Add(ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(path, cancellationToken), "image/png"));
            return result;
        });
    }

    [McpServerTool(Name = "halcon_profile_script")]
    [Description("Cycle-time profiler: instruments a saved .hdev or .hscript with per-statement count_seconds timers, runs it in HALCON, and returns per-stage elapsed_ms, share_pct, peak_memory_mb, top bottlenecks, taktBudgetMs pass/fail, and concrete optimization hints.")]
    public Task<CallToolResult> ProfileScript(string sessionId, string scriptVersionId, Output[] outputs,
        ScriptAnalysis analysis, InputBinding[]? inputs = null, SelectionUse[]? selections = null,
        JsonElement? parameters = null, double? taktBudgetMs = null, int timeoutSeconds = 120,
        string variant = "auto", CancellationToken cancellationToken = default) =>
        Reply(() => analysis.ProfileScript(sessionId, scriptVersionId, outputs, inputs, selections, parameters,
            taktBudgetMs, timeoutSeconds, variant, cancellationToken));

    [McpServerTool(Name = "halcon_import_script")]
    [Description("Import an existing customer .hdev or .hscript file from a local path, auto-detect referenced external dependencies (.shm/.ncm/.hdl/.hdvp/.hobj/.tup/.cal/.json/images), load sibling .hdvp procedures, report missing dependencies, and save it as a versioned script for debugging or refactoring.")]
    public CallToolResult ImportScript(string sessionId, string path, ScriptAnalysis analysis,
        string? name = null, bool autoImportDependencies = true) =>
        Reply(() => analysis.ImportScript(sessionId, path, name, autoImportDependencies));

    [McpServerTool(Name = "halcon_inspect_steps")]
    [Description("Debug a saved .hdev or .hscript by capturing intermediate iconic variables (region/xld/image) as overlay previews and object counts, so AI can see exactly which pipeline step lost a defect or introduced noise.")]
    public async Task<CallToolResult> InspectSteps(string sessionId, string scriptVersionId, StepProbe[] probes,
        ScriptAnalysis analysis, InputBinding[]? inputs = null, SelectionUse[]? selections = null,
        JsonElement? parameters = null, Output[]? extraOutputs = null, int timeoutSeconds = 120,
        string variant = "auto", CancellationToken cancellationToken = default)
    {
        return await Reply(async () =>
        {
            var report = await analysis.InspectSteps(sessionId, scriptVersionId, probes, inputs, selections, parameters,
                extraOutputs, timeoutSeconds, variant, cancellationToken);
            var result = Result(report);
            if (projects.Require(sessionId).PreviewPolicy != "local_only")
            {
                var json = result.StructuredContent!.Value;
                string runId = json.GetProperty("run_id").GetString()!;
                if (json.TryGetProperty("artifacts", out var arts) && arts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var art in arts.EnumerateArray())
                    {
                        if (art.TryGetProperty("kind", out var k) && k.GetString() == "preview" &&
                            art.TryGetProperty("name", out var n) && n.GetString() is { } name)
                        {
                            var (_, path) = projects.GetArtifact(sessionId, runId, name);
                            result.Content.Add(ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(path, cancellationToken), "image/png"));
                        }
                    }
                }
            }
            return result;
        });
    }

    [McpServerTool(Name = "halcon_generate_report")]
    [Description("Generate a customer-ready HTML and/or Markdown inspection acceptance report embedding overlay previews, Confusion Matrix, latency stats, and parameters.json.")]
    public CallToolResult GenerateReport(string sessionId, DeliveryExtensions deliveryExt,
        string? runId = null, string? batchId = null, string? title = null, string format = "both") =>
        Reply(() => deliveryExt.GenerateReport(sessionId, runId, batchId, title, format));

    [McpServerTool(Name = "halcon_export_integration")]
    [Description("Package a delivered run into a production C# (.NET 10 HDevEngine / HScriptEngine) integration project ZIP plus an optional encapsulated .hdvp procedure module.")]
    public CallToolResult ExportIntegration(string sessionId, string runId, DeliveryExtensions deliveryExt,
        string procedureName = "inspect_frame", bool exportHdvp = true) =>
        Reply(() => deliveryExt.ExportIntegration(sessionId, runId, procedureName, exportHdvp));

    [McpServerTool(Name = "halcon_export_dl_dataset")]
    [Description("Export confirmed ROIs or review-mode feedback (confirmed + missed boxes, excluding false positives) into a native MVTec HALCON Deep Learning .hdict dataset and portable ZIP (supports object_detection, anomaly_detection, segmentation).")]
    public Task<CallToolResult> ExportDlDataset(string sessionId, DeliveryExtensions deliveryExt,
        string taskType = "object_detection", string? interactionId = null, string[]? imageIds = null,
        string outputName = "dl_dataset.hdict", CancellationToken cancellationToken = default) =>
        Reply(() => deliveryExt.ExportDlDataset(sessionId, taskType, interactionId, imageIds, outputName, cancellationToken));

    [McpServerTool(Name = "halcon_present_result")]
    [Description("Finish an algorithm task in Chat: show results and attach the actual native script and portable ZIP for a completed or prepared run. Include both returned file links in the final answer. Check delivery_state before finishing. Set includeDelivery=false only for intermediate inspection or if the user declined a script. Previews accept PNG or source artifact names and respect local_only.")]
    public async Task<CallToolResult> Present(string sessionId, string runId, string[]? previews = null, bool includeDelivery = true)
    {
        return await Reply(async () =>
        {
            var run = projects.GetRun(sessionId, runId);
            bool showImages = projects.Require(sessionId).PreviewPolicy != "local_only";
            var available = (run.Result.Artifacts ?? []).Where(a => a.Kind == "preview").ToArray();
            if (showImages && previews is not null && previews.Any(name => !available.Any(a => a.Name == name || a.Source == name)))
                throw new PluginException("preview_not_found", "Choose a returned preview or source artifact name, or omit previews to show all images.");
            Delivery? delivery = null;
            string? deliveryError = null;
            string deliveryState = includeDelivery ? "run_pending" : "skipped";
            if (includeDelivery && run.Result.State is "completed" or "not_executed")
            {
                try
                {
                    // Legacy matching applies these operations in the worker, outside the saved program.
                    if (run.Input.Kind == "matching" && (run.Input.Templates?.Length != 1 ||
                        run.Input.Search is { Length: > 0 } || run.Input.Exclude is { Length: > 0 }))
                        throw new PluginException("native_source_incomplete",
                            "This legacy match uses worker-only operations. Save and execute a native program with all requested templates and ROI filters, then present that run.");
                    delivery = tasks.Deliver(sessionId, null, runId, reuse: true);
                    deliveryState = "ready";
                }
                catch (PluginException error)
                {
                    deliveryState = error.Code;
                    deliveryError = error.Message;
                }
                catch (IOException error)
                {
                    deliveryState = "delivery_io_error";
                    deliveryError = error.Message;
                }
            }
            else if (includeDelivery && run.Result.State != "running")
                deliveryState = "run_failed";
            var parametersFile = delivery?.Files.FirstOrDefault(f => f.Name.Equals("parameters.json", StringComparison.OrdinalIgnoreCase));
            var result = Result(new { run_id = run.Id, script_version_id = run.Input.ScriptVersionId,
                variant = run.Input.Variant,
                run.Result.State, run.Result.Algorithm, run.Result.Verification,
                run.Result.Code, run.Result.Message, run.Result.Data, artifacts = run.Result.Artifacts,
                delivery_state = deliveryState, delivery_error = deliveryError,
                delivery_id = delivery?.Id, script_and_zip = delivery is null ? null : EntryFiles(delivery),
                parameters_file = parametersFile });
            if (delivery is not null)
                foreach (var file in EntryFiles(delivery)) result.Content.Add(DeliveryLink(delivery, file));
            if (!showImages) return result;
            var images = available.Where(a => previews is null || previews.Contains(a.Name) ||
                (a.Source is not null && previews.Contains(a.Source))).ToArray();
            foreach (var artifact in images)
            {
                var (_, path) = projects.GetArtifact(sessionId, runId, artifact.Name);
                result.Content.Add(ImageContentBlock.FromBytes(await File.ReadAllBytesAsync(path), "image/png"));
            }
            return result;
        });
    }

    [McpServerTool(Name = "halcon_deliver_script")]
    [Description("Deliver a portable directory and ZIP with the actual .hscript/.hdev, original inputs, relative pointer tuples, parameters, selections and procedures. No plugin service is needed in that directory. For unexecuted source requiring bindings, first halcon_prepare_script and deliver its runId. Return both the native script and complete ZIP in Chat; keep required adjacent files together.")]
    public CallToolResult Deliver(string sessionId, string? scriptVersionId = null, string? runId = null) => Reply(() =>
    {
        var delivery = tasks.Deliver(sessionId, scriptVersionId, runId);
        var result = Result(delivery);
        foreach (var file in delivery.Files)
            result.Content.Add(DeliveryLink(delivery, file));
        return result;
    });

    static DeliveryFile[] EntryFiles(Delivery delivery) => [delivery.Files[0], delivery.Files[^1]];

    static ResourceLinkBlock DeliveryLink(Delivery delivery, DeliveryFile file) => new()
    {
        Uri = new System.Uri(file.Path).AbsoluteUri, Name = file.Name, MimeType = file.MimeType,
        Description = $"{delivery.ExecutionState}, {delivery.Verification}; SHA-256 {file.Sha256}"
    };

    [McpServerTool(Name = "halcon_record_feedback")]
    [Description("Record task feedback expressed in Chat against a specific run, artifact, selection or result item. Read this when revising the algorithm.")]
    public CallToolResult RecordFeedback(string sessionId, string runId, string note,
        string? artifact = null, string? itemId = null, string? selectionId = null) => Reply(() =>
    {
        var run = projects.GetRun(sessionId, runId);
        if (artifact is not null)
            projects.GetArtifact(sessionId, runId, artifact);
        Roi? roi = selectionId is null ? null : projects.Selection(sessionId, selectionId);
        var feedback = new Feedback(Contract.Id(), run.Id, "discussion", itemId, roi?.Geometry,
            artifact is null ? note : artifact + "\n" + note);
        tasks.RecordFeedback(sessionId, feedback);
        return feedback;
    });

    [McpServerTool(Name = "halcon_clean_workspace")]
    [Description("Clean a task's temporary files after the user requests cleanup. Stable delivered scripts remain available.")]
    public CallToolResult CleanWorkspace(string sessionId) => Reply(() =>
    {
        tasks.Clean(sessionId);
        return new { cleaned = sessionId };
    });
}
