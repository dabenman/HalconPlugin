using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace HalconPlugin;

public sealed class TaskWorkspace(Store store, Projects projects)
{
    public object View(string session)
    {
        var view = projects.View(session);
        return new
        {
            task = view, notes = store.Get<TaskNote>(session, "notes", session),
            script_format = ScriptFormatFor(session),
            legacy_bindings = view.Rois.Where(r => r.Role != "selection")
                .Select(r => new SelectionBinding(r.Role + "-" + r.Code.Replace('/', '-'), r)),
            scripts = store.List<ScriptVersion>(session, "script"),
            deliveries = store.List<Delivery>(session, "delivery").Select(d => new
            {
                d.Id, d.RunId, d.ScriptVersionId, d.ExecutionState, d.Verification,
                files = d.Files.Where(f => Path.GetExtension(f.Name) is ".hdev" or ".hscript" or ".zip" ||
                    f.Name.Equals("parameters.json", StringComparison.OrdinalIgnoreCase))
            }),
            interactions = store.List<Interaction>(session, "interaction"),
            assets = store.List<FileAsset>(session, "asset"), workspace = store.Workspace(session)
        };
    }

    public void RecordAppHost(string session, JsonElement status)
    {
        projects.Require(session);
        store.Put(session, "app_host", session, status.Clone());
        WriteRecord(session, "app-host.json", status);
    }

    public object AppHost(string session)
    {
        projects.Require(session);
        return new { app = store.Get<JsonElement?>(session, "app_host", session),
            note = "Capabilities are advertised features, not proof of an end-to-end desktop acceptance." };
    }

    public TaskNote Remember(string session, string summary, string[] facts, string[] openQuestions, int? revision)
    {
        lock (projects.SyncRoot)
        {
            projects.Require(session);
            var old = store.Get<TaskNote>(session, "notes", session);
            if (revision is not null && revision != (old?.Revision ?? 0))
                throw new PluginException("stale_revision", "Read the latest task notes before updating them.");
            var note = new TaskNote(summary, facts, openQuestions, (old?.Revision ?? 0) + 1);
            store.Put(session, "notes", session, note);
            WriteRecord(session, "notes.json", note);
            return note;
        }
    }

    public FileAsset ImportFile(string session, string path, string kind)
    {
        projects.Require(session);
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) ||
            !File.Exists(path))
            throw new PluginException("source_unavailable", "Supply the original local file explicitly provided for this task.");
        string name = Contract.Leaf(Path.GetFileName(path));
        string id = Contract.Id();
        string folder = Path.Combine(store.Workspace(session), "assets", id);
        Directory.CreateDirectory(folder);
        try
        {
            string destination = Path.Combine(folder, name);
            File.Copy(path, destination);
            var asset = new FileAsset(id, name, kind, name, Contract.Hash(destination), new FileInfo(destination).Length);
            store.Put(session, "asset", id, asset);
            return asset;
        }
        catch
        {
            Directory.Delete(folder, recursive: true);
            throw;
        }
    }

    public ScriptFormat ChooseFormat(string session, string engine, string userStatement, string source = "chat")
    {
        projects.Require(session);
        string term = engine == "hdev" ? "hdev" : "hscript";
        if (engine is not ("hdev" or "hscript") || string.IsNullOrWhiteSpace(userStatement) ||
            !userStatement.Contains(term, StringComparison.OrdinalIgnoreCase))
            throw new PluginException("script_format_required", "Quote the user's explicit HScript or HDevelop choice, or ask using halcon_choose_script_format.");
        var choice = new ScriptFormat(engine, source, userStatement);
        store.Put(session, "format", session, choice);
        return choice;
    }

    public ScriptFormat? ScriptFormatFor(string session) => store.Get<ScriptFormat>(session, "format", session);

    public ScriptVersion SaveScript(string session, string engine, string name, string script, SourceFile[]? dependencies,
        string? userFormatStatement = null, string sourceFormat = "native", JsonElement? defaultParameters = null)
    {
        lock (projects.SyncRoot)
        {
            projects.Require(session);
            if (sourceFormat == "body") script = NativeSource.Build(engine, script);
            else if (sourceFormat != "native")
                throw new PluginException("invalid_source_format", "Choose native or body source format.");
            ValidateSource(engine, name, script);
            var normalizedDefaults = Contract.NormalizeParameterObject(defaultParameters);
            if (userFormatStatement is not null)
                ChooseFormat(session, engine, userFormatStatement);
            var choice = ScriptFormatFor(session);
            if (choice?.Engine != engine)
                throw new PluginException("script_format_required", "The user has not chosen this format. Call halcon_choose_script_format and wait for the answer. If the user already specified it in Chat, pass their exact words as userFormatStatement.");
            dependencies ??= [];
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
            foreach (var source in dependencies)
            {
                if (!names.Add(Contract.Leaf(source.Name)))
                    throw new PluginException("invalid_dependency", "Each procedure must have a distinct file name.");
            }
            int revision = store.List<ScriptVersion>(session, "script").Count(s =>
                s.Engine == engine && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) + 1;
            string id = Contract.Id();
            string folder = ScriptDirectory(session, id);
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, name), script);
                foreach (var source in dependencies)
                    File.WriteAllText(Path.Combine(folder, source.Name), source.Text);
                if (normalizedDefaults is not null)
                    Contract.WritePretty(Path.Combine(folder, "parameters.json"), normalizedDefaults.Value);
                var version = new ScriptVersion(id, session, name, engine, revision,
                    Contract.Hash(Path.Combine(folder, name)), dependencies, DateTimeOffset.UtcNow, choice, normalizedDefaults);
                store.Put(session, "script", id, version);
                Contract.Write(Path.Combine(folder, "version.json"), version);
                return version;
            }
            catch
            {
                Directory.Delete(folder, recursive: true);
                throw;
            }
        }
    }

    static void ValidateSource(string engine, string name, string script)
    {
        Contract.Leaf(name);
        if (engine is not ("hscript" or "hdev") || !name.EndsWith("." + engine, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(script))
            throw new PluginException("invalid_script", "Provide native source with the selected .hscript or .hdev file extension.");
        if (engine == "hdev")
        {
            try
            {
                var document = XDocument.Parse(script);
                if (document.Root?.Name != "hdevelop" ||
                    !document.Root.Elements("procedure").Any(p => (string?)p.Attribute("name") == "main" && p.Element("body") is not null))
                    throw new InvalidDataException("A native HDevelop main procedure is required.");
            }
            catch (Exception error) when (error is System.Xml.XmlException or InvalidDataException)
            {
                throw new PluginException("invalid_script", error.Message, error);
            }
        }
    }

    string ScriptDirectory(string session, string id) => Path.Combine(store.Workspace(session), "scripts", Store.Id(id));

    public ScriptVersion Script(string session, string id)
    {
        projects.Require(session);
        return store.Get<ScriptVersion>(session, "script", id) ??
            throw new PluginException("not_found", "Script version not in this task.");
    }

    public object ReadScript(string session, string id)
    {
        var version = Script(session, id);
        return new { version, script = File.ReadAllText(Path.Combine(ScriptDirectory(session, id), version.Name)) };
    }

    public Run Run(string session, string scriptVersionId, InputBinding[]? inputs, SelectionUse[]? selections,
        JsonElement? parameters, Output[] outputs, int timeout, bool prepareOnly = false, string? requestId = null,
        string variant = "auto")
    {
        lock (projects.SyncRoot)
        {
            var version = Script(session, scriptVersionId);
            var effectiveParameters = Contract.MergeParameters(version.DefaultParameters, parameters);
            RunSubmission? submission = null;
            if (requestId is not null)
            {
                if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 300)
                    throw new PluginException("invalid_request_id", "Use a nonempty request ID of at most 300 characters.");
                static string Hash(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
                string key = Hash(requestId)[..32];
                string fingerprint = Hash(JsonSerializer.Serialize(new { scriptVersionId, inputs, selections, parameters = effectiveParameters, outputs, timeout, prepareOnly, variant }, Contract.Json));
                var previous = store.Get<RunSubmission>(session, "run_submission", key);
                if (previous is not null)
                {
                    if (previous.Fingerprint != fingerprint)
                        throw new PluginException("idempotency_conflict", "This request ID already refers to different run inputs. Use a new ID for an intentional new run.");
                    return projects.GetRun(session, previous.RunId);
                }
                submission = new(key, fingerprint, "");
            }
            var prepared = PrepareInputs(session, inputs ?? []);
            var bound = (selections ?? []).Select(s =>
                new SelectionBinding(Contract.Leaf(s.Name), projects.Selection(session, s.SelectionId, s.Revision))).ToArray();
            if (bound.Select(b => b.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != bound.Length)
                throw new PluginException("duplicate_binding", "Each selection binding needs a distinct name.");
            string source = File.ReadAllText(Path.Combine(ScriptDirectory(session, version.Id), version.Name));
            var dependencies = version.Dependencies.Select(s => new ScriptDependency(s.Name, s.Text)).ToArray();
            var image = prepared.FirstOrDefault(input => input.ImageInfo is not null)?.ImageInfo;
            return projects.Start(session, image?.Id, version.Engine, "script", source, null, null, null,
                null, outputs, effectiveParameters, dependencies, timeout, prepared, bound, version.Id, prepareOnly, submission, variant);
        }
    }

    public Run TuneParameters(string session, string baseRunId, JsonElement parameters, bool replaceAll = false,
        int timeout = 120, string? requestId = null, string? variant = null)
    {
        lock (projects.SyncRoot)
        {
            var baseRun = projects.GetRun(session, baseRunId);
            if (baseRun.Input.Kind != "script" || string.IsNullOrWhiteSpace(baseRun.Input.ScriptVersionId))
                throw new PluginException("invalid_run", "Fixed-script parameter tuning requires a base run created from a saved script version.");
            var version = Script(session, baseRun.Input.ScriptVersionId);
            var validatedOverrides = Contract.NormalizeParameterObject(parameters) ??
                throw new PluginException("invalid_parameters", "Provide a JSON object of parameter values to tune.");
            var merged = Contract.MergeParameters(baseRun.Input.Parameters ?? version.DefaultParameters, validatedOverrides, replaceAll);
            string effectiveVariant = variant ?? baseRun.Input.Variant ?? "auto";
            RunSubmission? submission = null;
            if (requestId is not null)
            {
                if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 300)
                    throw new PluginException("invalid_request_id", "Use a nonempty request ID of at most 300 characters.");
                static string Hash(string text) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
                string key = Hash(requestId)[..32];
                string fingerprint = Hash(JsonSerializer.Serialize(new { baseRunId, scriptVersionId = version.Id, parameters = merged, replaceAll, timeout, variant = effectiveVariant }, Contract.Json));
                var previous = store.Get<RunSubmission>(session, "run_submission", key);
                if (previous is not null)
                {
                    if (previous.Fingerprint != fingerprint)
                        throw new PluginException("idempotency_conflict", "This request ID already refers to different tuning parameters. Use a new ID for an intentional new run.");
                    return projects.GetRun(session, previous.RunId);
                }
                submission = new(key, fingerprint, "");
            }
            string source = File.ReadAllText(Path.Combine(ScriptDirectory(session, version.Id), version.Name));
            var dependencies = version.Dependencies.Select(s => new ScriptDependency(s.Name, s.Text)).ToArray();
            var prepared = baseRun.Input.Inputs ?? [];
            var bound = baseRun.Input.Bindings ?? [];
            var outputs = baseRun.Input.Outputs ?? [];
            var image = prepared.FirstOrDefault(input => input.ImageInfo is not null)?.ImageInfo ?? baseRun.Input.ImageInfo;
            return projects.Start(session, image?.Id, version.Engine, "script", source, null, null, null,
                null, outputs, merged, dependencies, timeout, prepared, bound, version.Id, false, submission, effectiveVariant);
        }
    }

    JobInput[] PrepareInputs(string session, InputBinding[] inputs)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        List<JobInput> prepared = [];
        foreach (var binding in inputs)
        {
            string name = Contract.Leaf(binding.Name);
            if (!names.Add(name))
                throw new PluginException("duplicate_binding", "Each input binding needs a distinct name.");
            if (binding.Kind == "image")
            {
                var image = projects.Image(session, binding.Id);
                prepared.Add(new(name, "image", "asset-" + name + Path.GetExtension(image.Name), image.Sha256, image));
            }
            else
            {
                FileAsset asset;
                if (binding.Kind == "artifact" && binding.RunId is not null)
                {
                    var (_, path) = projects.GetArtifact(session, binding.RunId, binding.Id);
                    asset = ImportFile(session, path, "artifact");
                }
                else if (binding.Kind == "file")
                    asset = store.Get<FileAsset>(session, "asset", binding.Id) ??
                        throw new PluginException("not_found", "File asset not in this task.");
                else
                    throw new PluginException("invalid_binding", "Bind an image, imported file, or declared run artifact.");
                prepared.Add(new(name, "file", "asset-" + name + Path.GetExtension(asset.File), asset.Sha256, SourceId: asset.Id));
            }
        }
        return prepared.ToArray();
    }

    public Interaction Request(string session, string question, string[]? imageIds, string[]? operations,
        string[]? roiPurposes = null, string? uiMode = null, UiModeOptions? uiOptions = null)
    {
        lock (projects.SyncRoot)
        {
            projects.Require(session);
            if (string.IsNullOrWhiteSpace(question))
                throw new PluginException("question_required", "Explain what information is needed from the user.");
            var mode = UiModeRegistry.Resolve(uiMode);
            operations ??= mode.DefaultOperations;
            if (operations.Length == 0 || operations.Any(op => op is not
                ("rectangle" or "rotated_rectangle" or "polygon" or "point" or "line" or "image" or "answer")))
                throw new PluginException("invalid_operation", "Choose supported selection operations.");
            // Agents may serialize an omitted optional list as []; both mean the task's images.
            if (imageIds is null || imageIds.Length == 0)
                imageIds = projects.View(session).Images.Select(i => i.Id).ToArray();
            imageIds = imageIds.Distinct().ToArray();
            foreach (string image in imageIds)
                projects.Image(session, image);
            // A single-image interaction can ask the user to supply its first image.
            bool canSupplyImage = mode.Id == "single" && operations.Contains("image");
            if (imageIds.Length < mode.MinImages && !canSupplyImage)
                throw new PluginException("image_required", $"UI mode '{mode.Id}' requires at least {mode.MinImages} imported images.");
            bool allowsDrawing = operations.Any(op => op is not ("image" or "answer"));
            if (roiPurposes is { Length: > 0 })
            {
                roiPurposes = roiPurposes.Select(purpose => purpose?.Trim() ?? "").ToArray();
                if (!allowsDrawing || roiPurposes.Any(purpose => purpose.Length is 0 or > 80) ||
                    roiPurposes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != roiPurposes.Length)
                    throw new PluginException("invalid_roi_purposes", "Provide a distinct, short purpose for each ROI and allow at least one drawing operation.");
            }
            if (imageIds.Length == 0 && allowsDrawing &&
                !operations.Contains("image"))
                throw new PluginException("image_required", "Import the task image before asking for a selection, or allow the user to provide an image.");
            UiModeOptions? normalizedOptions = NormalizeUiOptions(session, mode, imageIds, roiPurposes, uiOptions);
            var request = new Interaction(Contract.Id(), session, question, imageIds,
                operations.Distinct().ToArray(), "pending", 1,
                RoiPurposes: roiPurposes is { Length: > 0 } ? roiPurposes : null,
                UiMode: mode.Id == "single" ? null : mode.Id,
                UiOptions: normalizedOptions);
            store.Put(session, "interaction", request.Id, request);
            WriteRecord(session, "interactions/" + request.Id + ".json", request);
            return request;
        }
    }

    UiModeOptions? NormalizeUiOptions(string session, UiModeDefinition mode, string[] imageIds, string[]? roiPurposes, UiModeOptions? options)
    {
        string[]? purposeImages = options?.RoiPurposeImageIds is { Length: > 0 } pi ? pi : null;
        if (purposeImages is not null)
        {
            if (roiPurposes is null || purposeImages.Length != roiPurposes.Length ||
                purposeImages.Any(id => string.IsNullOrWhiteSpace(id) || !imageIds.Contains(id)))
                throw new PluginException("invalid_ui_options", "roiPurposeImageIds must match roiPurposes length and reference valid imageIds.");
        }
        if (mode.Id == "single") return purposeImages is null ? null : new UiModeOptions(RoiPurposeImageIds: purposeImages);
        if (mode.Id == "split")
        {
            string refId = string.IsNullOrWhiteSpace(options?.ReferenceImageId) ? imageIds[0] : options.ReferenceImageId;
            if (!imageIds.Contains(refId))
                throw new PluginException("invalid_ui_options", "referenceImageId must be one of the interaction's imageIds.");
            return new UiModeOptions(ReferenceImageId: refId, RoiPurposeImageIds: purposeImages);
        }
        if (mode.Id == "pairs")
        {
            int minPairs = options?.MinPairs ?? 3;
            if (minPairs is < 1 or > 50)
                throw new PluginException("invalid_ui_options", "minPairs must be between 1 and 50.");
            return new UiModeOptions(MinPairs: minPairs, RoiPurposeImageIds: purposeImages);
        }
        if (mode.Id == "stack")
        {
            string[]? labels = options?.LayerLabels is { Length: > 0 }
                ? options.LayerLabels.Select(l => (l ?? "").Trim()).ToArray()
                : null;
            return new UiModeOptions(SharedRoi: options?.SharedRoi ?? true, LayerLabels: labels, RoiPurposeImageIds: purposeImages);
        }
        if (mode.Id == "review")
        {
            string? runId = string.IsNullOrWhiteSpace(options?.ReviewRunId) ? null : options.ReviewRunId.Trim();
            ReviewBox[] boxes = options?.ReviewBoxes is { Length: > 0 } supplied
                ? supplied
                : runId is not null ? ExtractReviewBoxesFromRun(session, runId, imageIds) : [];
            var normalized = new List<ReviewBox>(boxes.Length);
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < boxes.Length; i++)
            {
                var b = boxes[i];
                string imgId = string.IsNullOrWhiteSpace(b.ImageId) ? imageIds[0] : b.ImageId;
                if (!imageIds.Contains(imgId))
                    throw new PluginException("invalid_ui_options", $"Review box '{b.Id}' references image '{imgId}' which is not in imageIds.");
                if (!double.IsFinite(b.Top) || !double.IsFinite(b.Left) || !double.IsFinite(b.Bottom) || !double.IsFinite(b.Right))
                    throw new PluginException("invalid_ui_options", "Review box coordinates must be finite numbers.");
                double top = Math.Min(b.Top, b.Bottom), bottom = Math.Max(b.Top, b.Bottom);
                double left = Math.Min(b.Left, b.Right), right = Math.Max(b.Left, b.Right);
                if (bottom - top < 1) { bottom = top + 1; }
                if (right - left < 1) { right = left + 1; }
                string boxId = string.IsNullOrWhiteSpace(b.Id) ? $"D{i + 1}" : b.Id.Trim();
                if (!seenIds.Add(boxId)) boxId = $"{boxId}_{i + 1}";
                normalized.Add(b with { Id = boxId, ImageId = imgId, Top = top, Left = left, Bottom = bottom, Right = right });
            }
            return new UiModeOptions(ReviewRunId: runId, ReviewBoxes: normalized.ToArray(), RoiPurposeImageIds: purposeImages);
        }
        return purposeImages is null ? null : new UiModeOptions(RoiPurposeImageIds: purposeImages);
    }

    ReviewBox[] ExtractReviewBoxesFromRun(string session, string runId, string[] imageIds)
    {
        var run = projects.GetRun(session, runId);
        if (run.Result.Data is not JsonElement data || data.ValueKind != JsonValueKind.Object)
            return [];
        if (!data.TryGetProperty("_objects", out var objects) || objects.ValueKind != JsonValueKind.Array)
            return [];
        var outputImageMap = (run.Input.Outputs ?? [])
            .Where(o => o.OverlayOn is not null)
            .ToDictionary(o => o.Name, o => run.Input.Inputs?.FirstOrDefault(i => i.Name == o.OverlayOn && i.Kind == "image")?.ImageInfo?.Id, StringComparer.OrdinalIgnoreCase);
        string fallbackImage = run.Input.ImageInfo?.Id is { } primary && imageIds.Contains(primary) ? primary : imageIds[0];
        var result = new List<ReviewBox>();
        int idx = 0;
        foreach (var item in objects.EnumerateArray())
        {
            if (!item.TryGetProperty("bounds", out var bounds)) continue;
            string? artifact = item.TryGetProperty("artifact", out var artProp) ? artProp.GetString() : null;
            string imgId = artifact is not null && outputImageMap.TryGetValue(artifact, out var mapped) && mapped is not null && imageIds.Contains(mapped)
                ? mapped : fallbackImage;
            string boxId = item.TryGetProperty("id", out var idProp) && idProp.GetString() is { Length: > 0 } rawId ? rawId : $"D{idx + 1}";
            int index = item.TryGetProperty("index", out var idxProp) ? idxProp.GetInt32() : idx + 1;
            result.Add(new ReviewBox(
                Id: boxId,
                ImageId: imgId,
                Top: bounds.GetProperty("top").GetDouble(),
                Left: bounds.GetProperty("left").GetDouble(),
                Bottom: bounds.GetProperty("bottom").GetDouble(),
                Right: bounds.GetProperty("right").GetDouble(),
                Label: $"#{index}",
                Artifact: artifact));
            idx++;
        }
        return result.ToArray();
    }

    public Interaction Interaction(string session, string id)
    {
        projects.Require(session);
        return store.Get<Interaction>(session, "interaction", id) ??
            throw new PluginException("not_found", "Interaction not in this task.");
    }

    public Interaction? LatestInteraction(string? session = null)
    {
        var list = string.IsNullOrWhiteSpace(session)
            ? store.ListAll<Interaction>("interaction", 30)
            : store.List<Interaction>(session, "interaction").Reverse().ToArray();
        return list.FirstOrDefault(i => i.State == "pending") ?? list.FirstOrDefault();
    }

    public Interaction Complete(string session, InteractionAnswer answer)
    {
        lock (projects.SyncRoot)
        {
            var request = Interaction(session, answer.Id);
            if (request.State != "pending")
            {
                if (request.SubmissionId == answer.SubmissionId)
                    return request;
                throw new PluginException("interaction_completed", "This interaction already has an answer.");
            }
            if (request.Revision != answer.Revision)
                throw new PluginException("stale_revision", "Reload the latest interaction.");
            if (string.IsNullOrWhiteSpace(answer.SubmissionId) || answer.State is not ("completed" or "cancelled"))
                throw new PluginException("invalid_answer", "Submit completed or cancelled with a stable submission ID.");
            var selected = answer.State == "cancelled" ? [] : answer.Selections;
            var supplemental = answer.State == "cancelled" ? [] : answer.SupplementalSelections ?? [];
            var pairs = answer.State == "cancelled" ? null : answer.Pairs;
            if (answer.State == "completed" && request.UiMode == "pairs")
            {
                int minPairs = request.UiOptions?.MinPairs ?? 3;
                if (pairs is null || pairs.Length < minPairs)
                    throw new PluginException("pairs_required", $"Provide at least {minPairs} complete Left/Right point pairs.");
                var pairSelections = new List<RoiRevisionRef>();
                foreach (var pair in pairs)
                {
                    var left = projects.Selection(session, pair.Left.Id, pair.Left.Revision, confirmed: false);
                    var right = projects.Selection(session, pair.Right.Id, pair.Right.Revision, confirmed: false);
                    if (left.ImageId == right.ImageId)
                        throw new PluginException("invalid_selection", "Each point pair must link points on two different images.");
                    pairSelections.Add(pair.Left);
                    pairSelections.Add(pair.Right);
                }
                if (selected.Length == 0) selected = pairSelections.ToArray();
            }
            if (answer.State == "completed" && request.RoiPurposes is { Length: > 0 } purposes &&
                (selected.Length != purposes.Length || selected.Select(reference => reference.Id).Distinct().Count() != purposes.Length))
                throw new PluginException("roi_count_mismatch", $"Choose exactly {purposes.Length} distinct ROIs, one for each requested purpose.");
            if (supplemental.Length > 0 && (request.RoiPurposes is not { Length: > 0 } ||
                selected.Concat(supplemental).Select(reference => reference.Id).Distinct().Count() != selected.Length + supplemental.Length))
                throw new PluginException("invalid_selection", "Supplemental ROIs must be distinct from the requested selections.");
            List<Roi> confirmed = [];
            foreach (var reference in selected.Concat(supplemental))
            {
                var roi = projects.Selection(session, reference.Id, reference.Revision, confirmed: false);
                if (!request.Operations.Contains(roi.Geometry.Shape) || !request.ImageIds.Contains(roi.ImageId))
                    throw new PluginException("invalid_selection", "This selection is outside the interaction's requested images or operations.");
                confirmed.Add(roi with { ConfirmedRevision = roi.Revision });
            }
            foreach (string image in answer.ImageIds)
                if (!request.ImageIds.Contains(projects.Image(session, image).Id))
                    throw new PluginException("invalid_selection", "Choose an image offered by this interaction.");
            ReviewFeedback? reviewFeedback = null;
            if (answer.State == "completed" && request.UiMode == "review")
            {
                var boxes = request.UiOptions?.ReviewBoxes ?? [];
                var decisions = (answer.ReviewDecisions ?? [])
                    .ToDictionary(d => d.BoxId, d => d.Status, StringComparer.OrdinalIgnoreCase);
                List<ReviewBox> kept = [];
                List<ReviewBox> fps = [];
                foreach (var box in boxes)
                {
                    string status = decisions.TryGetValue(box.Id, out var s) ? s : "keep";
                    if (string.Equals(status, "false_positive", StringComparison.OrdinalIgnoreCase))
                        fps.Add(box);
                    else
                        kept.Add(box);
                }
                reviewFeedback = new ReviewFeedback(request.UiOptions?.ReviewRunId, kept.ToArray(), fps.ToArray(), selected);
            }
            if (answer.State == "completed" && request.UiMode != "review" && selected.Length == 0 &&
                answer.ImageIds.Length == 0 && string.IsNullOrWhiteSpace(answer.Answer))
                throw new PluginException("answer_required", "Choose an image or selection, or enter an answer.");
            var result = request with { State = answer.State, Revision = request.Revision + 1,
                Selections = selected, SelectedImageIds = answer.State == "cancelled" ? [] : answer.ImageIds,
                SelectionSnapshots = confirmed.ToArray(), SupplementalSelections = supplemental,
                Pairs = pairs, ReviewFeedback = reviewFeedback,
                RoiAssignments = answer.State == "completed" && request.RoiPurposes is { } requested
                    ? requested.Zip(selected, (purpose, selection) => new RoiPurposeAssignment(purpose, selection)).ToArray()
                    : null,
                Answer = answer.State == "cancelled" ? null : answer.Answer,
                SubmissionId = answer.SubmissionId, Completed = DateTimeOffset.UtcNow };
            var writes = confirmed.Select(r => (Kind: "roi", Id: r.Id, Value: (object)r))
                .Append(("interaction", result.Id, (object)result));
            store.PutObjects(session, writes);
            WriteRecord(session, $"interactions/{result.Id}-r{result.Revision}.json", result);
            if (reviewFeedback is not null && reviewFeedback.RunId is { Length: > 0 } revRunId)
            {
                string summary = $"Review triage: {reviewFeedback.Confirmed.Length} confirmed, {reviewFeedback.FalsePositives.Length} false_positive, {reviewFeedback.Missed.Length} missed.";
                RecordFeedback(session, new Feedback(Contract.Id(), revRunId, "review", null, null, summary));
            }
            return result;
        }
    }

    public Interaction Reopen(string session, string id)
    {
        lock (projects.SyncRoot)
        {
            var previous = Interaction(session, id);
            var next = previous with { State = "pending", Revision = previous.Revision + 1,
                SubmissionId = null, Completed = null };
            store.Put(session, "interaction", id, next);
            WriteRecord(session, "interactions/" + id + ".json", next);
            return next;
        }
    }

    public void OfferImage(string session, string id, string imageId)
    {
        lock (projects.SyncRoot)
        {
            var request = Interaction(session, id);
            if (request.State != "pending")
                throw new PluginException("interaction_completed", "This question has already been answered.");
            var updated = request with { ImageIds = request.ImageIds.Append(imageId).Distinct().ToArray() };
            store.Put(session, "interaction", id, updated);
            WriteRecord(session, "interactions/" + id + ".json", updated);
        }
    }

    public Delivery Deliver(string session, string? scriptVersionId, string? runId, bool reuse = false)
    {
        lock (projects.SyncRoot)
        {
            projects.Require(session);
            if ((scriptVersionId is null) == (runId is null))
                throw new PluginException("delivery_source_required", "Choose exactly one script version or run.");
            var run = runId is null ? null : projects.GetRun(session, runId);
            if (run?.Result.State == "running")
                throw new PluginException("run_incomplete", "Wait for the run to finish before delivering its snapshot.");
            var version = scriptVersionId is null ? null : Script(session, scriptVersionId);
            var runVersion = run?.Input.ScriptVersionId is null ? null : Script(session, run.Input.ScriptVersionId);
            if (reuse && run is not null)
            {
                var existing = store.List<Delivery>(session, "delivery").LastOrDefault(d => d.RunId == runId &&
                    d.ExecutionState == run.Result.State && d.Verification == run.Result.Verification &&
                    d.Files.All(f => File.Exists(f.Path)) &&
                    (run.Result.Artifacts ?? []).All(a => d.Files.Any(f => f.Name == a.Name && f.Sha256 == a.Sha256)));
                if (existing is not null) return existing;
            }
            string source = run is null ? ScriptDirectory(session, version!.Id) : store.RunDirectory(session, run.Id);
            string entry = version?.Name ?? run!.Input.Script!;
            var files = new[] { entry }.Concat(version?.Dependencies.Select(d => d.Name) ?? run!.Input.Dependencies ?? [])
                .Concat(run?.Input.Inputs?.Select(i => i.File) ?? []);
            if (run is null && File.Exists(Path.Combine(source, "parameters.json")))
                files = files.Concat(["parameters.json"]);
            if (run is not null)
                files = files.Concat(new[] { run.Input.Image, "inputs.json", "image.tup", "parameters.json", "references.json" }
                    .OfType<string>().Where(name => File.Exists(Path.Combine(source, name))))
                    .Concat(Directory.EnumerateFiles(source, "*.tup").Select(path => Path.GetFileName(path)))
                    .Concat(run.Input.Models?.Select(m => m.Id + ".shm") ?? [])
                    .Concat(Directory.EnumerateFiles(source, "reference-*").Select(path => Path.GetFileName(path)))
                    .Concat(Directory.EnumerateFiles(source, "binding-*.hobj").Select(path => Path.GetFileName(path)));
            if (run is not null)
                files = files.Concat((run.Result.Artifacts ?? []).Select(a => a.Name));
            string id = Contract.Id();
            string directory = Path.Combine(store.Root, "deliveries", Store.Id(session), id);
            Directory.CreateDirectory(directory);
            List<DeliveryFile> delivered = [];
            try
            {
                foreach (string file in files.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string name = Contract.Leaf(file);
                    string path = Path.Combine(source, name);
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new PluginException("forbidden", "Linked files cannot be delivered.");
                    string deliveredName = name == entry && runVersion is not null ? runVersion.Name : name;
                    string destination = Path.Combine(directory, deliveredName);
                    File.Copy(path, destination);
                    delivered.Add(new(deliveredName, destination, MimeType(deliveredName), new FileInfo(destination).Length, Contract.Hash(destination)));
                }
                ValidateDelivery(directory, delivered.Where(f => Path.GetExtension(f.Name).ToLowerInvariant() is ".hdev" or ".hscript" or ".hdvp"),
                    (run?.Input.Outputs ?? []).Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
                // Input pointer tuples contain relative names. Copy them with all bindings
                // and inputs, then prove the closure without regenerating worker snapshots.
                string AvailableName(string stem, string extension)
                {
                    string name = stem + extension;
                    for (int suffix = 1; File.Exists(Path.Combine(directory, name)); suffix++) name = stem + "-" + suffix + extension;
                    return name;
                }
                string readmeName = AvailableName("README", ".txt");
                string readme = Path.Combine(directory, readmeName);
                File.WriteAllText(readme, "HALCON portable delivery\nKeep this directory together.\n" +
                    "Open the native script with this directory as the working directory.\n" +
                    "Inputs, parameters (parameters.json), confirmed selections and procedures are included.\n" +
                    "Tune algorithm parameters by editing parameters.json without modifying the native script.\n" +
                    "If parameters.json is missing or invalid, parameterized scripts fall back to their top-of-script defaults.\n" +
                    "No plugin service is required; a compatible HALCON runtime and license are required.\n" +
                    (run is null ? "Not executed. Bind task inputs before executing source that reads snapshot files.\n" : ""));
                delivered.Add(new(readmeName, readme, "text/plain", new FileInfo(readme).Length, Contract.Hash(readme)));
                string zipName = AvailableName("project-files", ".zip");
                string zip = Path.Combine(directory, zipName);
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                    foreach (var file in delivered)
                        archive.CreateEntryFromFile(file.Path, file.Name);
                delivered.Add(new(zipName, zip, "application/zip", new FileInfo(zip).Length, Contract.Hash(zip)));
                var delivery = new Delivery(id, session, version?.Id ?? run?.Input.ScriptVersionId, runId,
                    run?.Result.State ?? "not_executed", run?.Result.Verification ?? "not_evaluated", delivered.ToArray());
                store.Put(session, "delivery", id, delivery);
                Contract.Write(Path.Combine(directory, AvailableName("delivery", ".json")), delivery);
                return delivery;
            }
            catch
            {
                Directory.Delete(directory, recursive: true);
                throw;
            }
        }
    }

    static void ValidateDelivery(string directory, IEnumerable<DeliveryFile> sources, HashSet<string> producedFiles)
    {
        foreach (var source in sources)
        {
            string text = File.ReadAllText(source.Path);
            if (Path.GetExtension(source.Name).ToLowerInvariant() is ".hdev" or ".hdvp")
                text = string.Join('\n', XDocument.Parse(text).Descendants("body").Elements("l").Select(e => e.Value));
            foreach (string line in text.Split('\n').Where(l => !l.TrimStart().StartsWith('*')))
            {
                if (Regex.IsMatch(line, @"'[A-Za-z]:[/\\]|'\\\\"))
                    throw new PluginException("nonportable_source", "Native source contains an absolute path. Bind the original as an input and use a relative name before delivery.");
                var read = Regex.Match(line,
                    @"^\s*(?:read_(?:tuple|dict|shape_model|ncc_model|metrology_model)\s*\(\s*'([^']+)'|read_(?:object|image)\s*\(\s*[^,']+,\s*'([^']+)')");
                if (!read.Success) continue;
                string name = read.Groups[1].Success ? read.Groups[1].Value : read.Groups[2].Value;
                if (name.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(name) ||
                    (!File.Exists(Path.Combine(directory, name)) && !producedFiles.Contains(name)))
                    throw new PluginException("delivery_dependency_missing", "Missing relative input " + name +
                        ". Prepare bindings with halcon_prepare_script, or run the script, then deliver that runId.");
            }
        }
    }

    public void Clean(string session)
    {
        lock (projects.SyncRoot)
        {
            projects.Require(session);
            if (projects.View(session).Runs.Any(r => r.Status == "running"))
                throw new PluginException("worker_busy", "Finish or cancel the current run before cleaning this task.");
            string path = Path.GetFullPath(store.Workspace(session));
            string allowed = Path.GetFullPath(Path.Combine(store.Root, "sessions")) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
                throw new PluginException("forbidden", "Workspace path is outside the task directory.");
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            projects.Close(session);
        }
    }

    public void RecordFeedback(string session, Feedback feedback)
    {
        projects.Require(session);
        store.Put(session, "feedback", feedback.Id, feedback);
        WriteRecord(session, "interactions/feedback-" + feedback.Id + ".json", feedback);
    }

    static string MimeType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".hdev" or ".hdvp" => "application/xml", ".hscript" => "text/plain",
        ".png" => "image/png", ".json" => "application/json", _ => "application/octet-stream"
    };

    void WriteRecord<T>(string session, string name, T value)
    {
        string path = Path.Combine(store.Workspace(session), name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Contract.Write(path, value);
    }
}
