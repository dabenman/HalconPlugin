using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HalconPlugin;

public sealed record RoiEdit(string? Id, int? Revision, string ImageId, string? Name, string? Role, Geometry Geometry);
public sealed record RoiRevision(string Id, int Revision);
public sealed record ScriptDependency(string Name, string Text);

public sealed class Projects(Store store, WorkerClient workers, IHostApplicationLifetime lifetime)
{
    readonly object gate = new();
    internal object SyncRoot => gate;
    readonly ConcurrentDictionary<string, CancellationTokenSource> active = new();

    public Session Create(string name, string previewPolicy)
    {
        if (previewPolicy is not ("local_only" or "preview" or "full_preview"))
            throw new PluginException("invalid_policy", "Choose local_only, preview, or full_preview.");
        var session = new Session(Contract.Id(), Text(name, 100), previewPolicy);
        store.Put(session.Id, "session", session.Id, session);
        return session;
    }

    public Session Require(string id)
    {
        var session = store.Get<Session>(id, "session", id) ??
            throw new PluginException("not_found", "Session not found.");
        if (session.Closed)
            throw new PluginException("session_closed", "This session is closed.");
        return session;
    }

    public Session? LatestSession() =>
        store.ListAll<Session>("session", 20).FirstOrDefault(s => !s.Closed);

    public SessionView View(string id)
    {
        lock (gate)
        {
            var session = Require(id);
            var rois = store.List<Roi>(id, "roi");
            var models = store.List<ModelSnapshot>(id, "model").Select(model => model with
            {
                Stale = model.Stale || !rois.Any(r => r.Id == model.RoiId && r.Confirmed && r.Revision == model.Revision)
            }).ToArray();
            var runs = store.List<Run>(id, "run").Reverse().Select(run =>
                new RunSummary(run.Id, run.Result.State, run.Result.Algorithm, run.Created, run.Input.ImageInfo?.Id, run.Input.Variant)).ToArray();
            return new(session, store.List<ImageInfo>(id, "image"), rois.Where(r => !r.Deleted).ToArray(),
                runs, models, store.List<Feedback>(id, "feedback"));
        }
    }

    public async Task<ImageInfo> ImportPath(string session, string? path, string source, CancellationToken token, bool preview = true)
    {
        Require(session);
        if (source is not ("path" or "attachment"))
            throw new PluginException("invalid_source", "Choose path or attachment.");
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            throw new PluginException("source_unavailable", "Supply a host-provided original attachment path or a user-selected absolute local file path.");
        string fullPath = Path.GetFullPath(path);
        Stream stream;
        try { stream = File.OpenRead(fullPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { throw new PluginException("source_unavailable", "The original file is not readable by the local server.", e); }
        await using (stream)
            return await Import(session, Path.GetFileName(fullPath), source, stream, token, preview);
    }

    public async Task<ImageInfo> Import(string session, string name, string source, Stream stream, CancellationToken token, bool preview = true)
    {
        Require(session);
        string id = Contract.Id();
        string folder = store.ImageDirectory(session, id);
        string file = OriginalName(name);
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, file);
            await using (var destination = File.Create(path))
                await stream.CopyToAsync(destination, token);
            string hash = Contract.Hash(path);
            string inspectVariant = TryPeekImageDimensions(path, out int peekW, out int peekH) &&
                (peekW > WorkerClient.AutoXlThreshold || peekH > WorkerClient.AutoXlThreshold) &&
                WorkerClient.HasXlWorker ? "xl" : "standard";
            var job = new Job(Contract.Version, id, "inspect", Image: file, Preview: preview, Variant: inspectVariant);
            var result = await workers.Execute(job, folder, token);
            if (result.State != "completed" && inspectVariant == "standard" && WorkerClient.HasXlWorker)
            {
                var xlResult = await workers.Execute(job with { Variant = "xl" }, folder, token);
                if (xlResult.State == "completed")
                {
                    result = xlResult;
                    inspectVariant = "xl";
                }
            }
            if (result.State != "completed")
                throw new PluginException(result.Code ?? "import_failed", result.Message ?? "Could not decode this image.");
            var data = (JsonElement)result.Data!;
            lock (gate)
            {
                Require(session);
                int index = store.List<ImageInfo>(session, "image").Length + 1;
                int width = data.GetProperty("width").GetInt32();
                int height = data.GetProperty("height").GetInt32();
                bool requiresXl = inspectVariant == "xl" || width > WorkerClient.AutoXlThreshold || height > WorkerClient.AutoXlThreshold;
                var image = new ImageInfo(id, $"I{index}", name, source, hash,
                    width, height,
                    data.GetProperty("pixel_type").GetString()!, data.GetProperty("channels").GetInt32(),
                    data.GetProperty("image_count").GetInt32(), data.GetProperty("preview_width").GetInt32(),
                    data.GetProperty("preview_height").GetInt32(), requiresXl);
                store.Put(session, "image", id, image);
                return image;
            }
        }
        catch
        {
            Directory.Delete(folder, recursive: true);
            throw;
        }
    }

    static string OriginalName(string original) => "input" + Contract.Leaf(original).SelectExtension();

    static bool TryPeekImageDimensions(string path, out int width, out int height)
    {
        width = 0; height = 0;
        try
        {
            Span<byte> header = stackalloc byte[32];
            using var stream = File.OpenRead(path);
            int read = stream.Read(header);
            // PNG: 8-byte signature + IHDR chunk (length 4 + 'IHDR' 4 + width BE 4 + height BE 4)
            if (read >= 24 && header[0] == 0x89 && header[1] == (byte)'P' && header[2] == (byte)'N' && header[3] == (byte)'G' &&
                header[12] == (byte)'I' && header[13] == (byte)'H' && header[14] == (byte)'D' && header[15] == (byte)'R')
            {
                width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
                height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
                return width > 0 && height > 0;
            }
            // BMP: 'BM' + BITMAPINFOHEADER (size >= 40) at offset 14 -> width LE at 18, height LE at 22
            if (read >= 26 && header[0] == (byte)'B' && header[1] == (byte)'M' &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header[14..18]) >= 40)
            {
                width = Math.Abs(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header[18..22]));
                height = Math.Abs(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header[22..26]));
                return width > 0 && height > 0;
            }
        }
        catch { }
        return false;
    }

    public ImageInfo Image(string session, string id)
    {
        Require(session);
        return store.Get<ImageInfo>(session, "image", id) ?? throw new PluginException("not_found", "Image not in this session.");
    }

    public string Preview(string session, string image) =>
        Path.Combine(store.ImageDirectory(session, Image(session, image).Id), "preview.png");

    public async Task EnsurePreview(string session, string imageId)
    {
        var image = Image(session, imageId);
        if (File.Exists(Preview(session, imageId))) return;
        string folder = store.ImageDirectory(session, imageId);
        var result = await workers.Execute(new(Contract.Version, Contract.Id(), "inspect", Image: OriginalName(image.Name),
            Variant: image.RequiresXl ? "xl" : "standard"), folder);
        if (result.State != "completed") throw new PluginException(result.Code ?? "preview_failed", result.Message ?? "Could not create a display preview.");
        var data = (JsonElement)result.Data!;
        store.Put(session, "image", imageId, image with { PreviewWidth = data.GetProperty("preview_width").GetInt32(), PreviewHeight = data.GetProperty("preview_height").GetInt32() });
    }

    public async Task<(CropPatchInfo Info, string Path)> CropPatch(string session, string imageId,
        double row1, double column1, double row2, double column2, int maxSide = 1600, bool enhanceContrast = false,
        CancellationToken cancellation = default)
    {
        var image = Image(session, imageId);
        if (!double.IsFinite(row1) || !double.IsFinite(column1) || !double.IsFinite(row2) || !double.IsFinite(column2))
            throw new PluginException("invalid_crop", "Crop coordinates must be finite numbers.");
        int r1 = Math.Clamp((int)Math.Floor(Math.Min(row1, row2)), 0, Math.Max(0, image.Height - 1));
        int c1 = Math.Clamp((int)Math.Floor(Math.Min(column1, column2)), 0, Math.Max(0, image.Width - 1));
        int r2 = Math.Clamp((int)Math.Ceiling(Math.Max(row1, row2)), r1, Math.Max(0, image.Height - 1));
        int c2 = Math.Clamp((int)Math.Ceiling(Math.Max(column1, column2)), c1, Math.Max(0, image.Width - 1));
        int clampedMax = Math.Clamp(maxSide, 64, 4096);

        string imageFolder = store.ImageDirectory(session, imageId);
        string cropsDir = Path.Combine(imageFolder, "crops");
        Directory.CreateDirectory(cropsDir);
        string key = $"{r1}_{c1}_{r2}_{c2}_{clampedMax}_{(enhanceContrast ? 1 : 0)}";
        string pngPath = Path.Combine(cropsDir, key + ".png");
        string metaPath = Path.Combine(cropsDir, key + ".json");
        if (File.Exists(pngPath) && File.Exists(metaPath))
        {
            try { return (Contract.Read<CropPatchInfo>(metaPath), pngPath); }
            catch { /* Re-render if cache metadata is corrupt. */ }
        }

        // Keep native worker paths short while retaining session isolation.
        string tempDir = Path.Combine(store.Workspace(session), "crop_" + Contract.Id()[..12]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string origName = OriginalName(image.Name);
            string origSrc = Path.Combine(imageFolder, origName);
            string origDst = Path.Combine(tempDir, origName);
            try { File.CreateSymbolicLink(origDst, origSrc); }
            catch { File.Copy(origSrc, origDst, overwrite: true); }

            var spec = new CropSpec(r1, c1, r2, c2, clampedMax, enhanceContrast);
            string variant = image.RequiresXl && WorkerClient.HasXlWorker ? "xl" : "standard";
            var job = new Job(Contract.Version, Contract.Id(), "crop", Image: origName, TimeoutSeconds: 60, Variant: variant, Crop: spec);
            var result = await workers.Execute(job, tempDir, cancellation);
            if (result.State != "completed" && variant == "standard" && WorkerClient.HasXlWorker && WorkerClient.IsXlRequiredError(result))
                result = await workers.Execute(job with { Variant = "xl" }, tempDir, cancellation);
            if (result.State != "completed")
                throw new PluginException(result.Code ?? "crop_failed", result.Message ?? "Could not crop this image region.");

            var data = (JsonElement)result.Data!;
            static double? OptDouble(JsonElement el, string prop) =>
                el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            var info = new CropPatchInfo(
                imageId,
                data.GetProperty("image_width").GetInt32(),
                data.GetProperty("image_height").GetInt32(),
                data.GetProperty("row1").GetInt32(),
                data.GetProperty("column1").GetInt32(),
                data.GetProperty("row2").GetInt32(),
                data.GetProperty("column2").GetInt32(),
                data.GetProperty("output_width").GetInt32(),
                data.GetProperty("output_height").GetInt32(),
                data.GetProperty("scale").GetDouble(),
                data.GetProperty("pixel_type").GetString()!,
                data.GetProperty("channels").GetInt32(),
                OptDouble(data, "min_gray"),
                OptDouble(data, "max_gray"),
                OptDouble(data, "mean_gray"),
                OptDouble(data, "std_gray"),
                enhanceContrast);

            string produced = Path.Combine(tempDir, "crop.png");
            File.Copy(produced, pngPath, overwrite: true);
            Contract.Write(metaPath, info);
            return (info, pngPath);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public async Task<JsonElement> LineProfile(string session, string imageId,
        double row1, double column1, double row2, double column2, int maxSamples = 512,
        CancellationToken cancellation = default)
    {
        var image = Image(session, imageId);
        if (!double.IsFinite(row1) || !double.IsFinite(column1) || !double.IsFinite(row2) || !double.IsFinite(column2))
            throw new PluginException("invalid_profile", "Line coordinates must be finite numbers.");
        string imageFolder = store.ImageDirectory(session, imageId);
        string variant = image.RequiresXl && WorkerClient.HasXlWorker ? "xl" : "standard";
        var job = new Job(Contract.Version, Contract.Id(), "line_profile", Image: OriginalName(image.Name),
            TimeoutSeconds: 60, Variant: variant, LineProfile: new LineProfileSpec(row1, column1, row2, column2, maxSamples));
        var result = await workers.Execute(job, imageFolder, cancellation);
        if (result.State != "completed")
            throw new PluginException(result.Code ?? "profile_failed", result.Message ?? "Could not compute line profile.");
        return (JsonElement)result.Data!;
    }

    public async Task<JsonElement> PixelPatch(string session, string imageId, int row, int column, int radius = 16,
        CancellationToken cancellation = default)
    {
        var image = Image(session, imageId);
        string imageFolder = store.ImageDirectory(session, imageId);
        string variant = image.RequiresXl && WorkerClient.HasXlWorker ? "xl" : "standard";
        var job = new Job(Contract.Version, Contract.Id(), "pixel_patch", Image: OriginalName(image.Name),
            TimeoutSeconds: 60, Variant: variant, PixelPatch: new PixelPatchSpec(row, column, radius));
        var result = await workers.Execute(job, imageFolder, cancellation);
        if (result.State != "completed" && variant == "standard" && WorkerClient.HasXlWorker && WorkerClient.IsXlRequiredError(result))
            result = await workers.Execute(job with { Variant = "xl" }, imageFolder, cancellation);
        if (result.State != "completed")
            throw new PluginException(result.Code ?? "pixel_patch_failed", result.Message ?? "Could not read pixel values.");
        return (JsonElement)result.Data!;
    }

    public async Task<(JsonElement Info, string Path)> RenderColormap(string session, string imageId,
        string map = "turbo", double? zMin = null, double? zMax = null, int maxSide = 1600,
        CancellationToken cancellation = default)
    {
        var image = Image(session, imageId);
        string normMap = (map ?? "turbo").Trim().ToLowerInvariant();
        if (normMap is not ("gray" or "jet" or "turbo"))
            throw new PluginException("invalid_colormap", "Supported colormaps: gray, jet, turbo.");
        string imageFolder = store.ImageDirectory(session, imageId);
        string cmapDir = Path.Combine(imageFolder, "colormaps");
        Directory.CreateDirectory(cmapDir);
        string key = $"{normMap}_{zMin?.ToString("G6") ?? "auto"}_{zMax?.ToString("G6") ?? "auto"}_{Math.Clamp(maxSide, 64, 4096)}";
        string pngPath = Path.Combine(cmapDir, key + ".png");
        string metaPath = Path.Combine(cmapDir, key + ".json");
        if (File.Exists(pngPath) && File.Exists(metaPath))
        {
            try { return (Contract.Read<JsonElement>(metaPath), pngPath); }
            catch { }
        }
        // Keep native worker paths short while retaining session isolation.
        string tempDir = Path.Combine(store.Workspace(session), "map_" + Contract.Id()[..12]);
        Directory.CreateDirectory(tempDir);
        try
        {
            string origName = OriginalName(image.Name);
            string origSrc = Path.Combine(imageFolder, origName);
            string origDst = Path.Combine(tempDir, origName);
            try { File.CreateSymbolicLink(origDst, origSrc); }
            catch { File.Copy(origSrc, origDst, overwrite: true); }

            string variant = image.RequiresXl && WorkerClient.HasXlWorker ? "xl" : "standard";
            var job = new Job(Contract.Version, Contract.Id(), "colormap", Image: origName,
                TimeoutSeconds: 60, Variant: variant, Colormap: new ColormapSpec(normMap, zMin, zMax, maxSide));
            var result = await workers.Execute(job, tempDir, cancellation);
            if (result.State != "completed")
                throw new PluginException(result.Code ?? "colormap_failed", result.Message ?? "Could not render colormap.");
            var info = (JsonElement)result.Data!;
            File.Copy(Path.Combine(tempDir, "colormap.png"), pngPath, overwrite: true);
            Contract.Write(metaPath, info);
            return (info, pngPath);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    public Roi SaveRoi(string session, RoiEdit edit)
    {
        lock (gate)
        {
            var image = Image(session, edit.ImageId);
            edit.Geometry.Validate(image.Width, image.Height);
            if (edit.Role is not (null or "selection" or "template" or "search" or "exclude"))
                throw new PluginException("invalid_role", "Use a generic selection or a legacy ROI role.");
            var all = store.List<Roi>(session, "roi").Where(r => r.ImageId == image.Id).ToArray();
            string name = string.IsNullOrWhiteSpace(edit.Name)
                ? SelectionName(store.List<Roi>(session, "roi").Length, PreferChinese(session))
                : Text(edit.Name, 80);
            string role = edit.Role ?? "selection";
            if (all.Any(r => r.Id != edit.Id && !r.Deleted && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new PluginException("duplicate_name", "This image already has an ROI with that name.");

            Roi roi;
            if (edit.Id is null)
            {
                roi = new(Contract.Id(), image.Id, $"{image.Code}/R{all.Length + 1}", name, role, edit.Geometry, 1, null);
            }
            else
            {
                var old = FindRevision(session, new(edit.Id, edit.Revision ?? 0));
                if (old.ImageId != edit.ImageId)
                    throw new PluginException("invalid_roi", "An ROI cannot move to a different original image.");
                if (old.Name == name && old.Role == role && SameGeometry(old.Geometry, edit.Geometry))
                    return old;
                roi = old with { Name = name, Role = role, Geometry = edit.Geometry, Revision = old.Revision + 1 };
            }
            store.Put(session, "roi", roi.Id, roi);
            return roi;
        }
    }

    static bool SameGeometry(Geometry a, Geometry b) =>
        a with { Points = null } == b with { Points = null } &&
        (a.Points ?? []).SequenceEqual(b.Points ?? []);

    bool PreferChinese(string session)
    {
        var interactions = store.List<Interaction>(session, "interaction");
        var latest = interactions.LastOrDefault();
        if (latest is not null)
        {
            string combined = latest.Question + " " + string.Join(' ', latest.RoiPurposes ?? []);
            return IsChinese(combined);
        }
        return IsChinese(Require(session).Name);
    }

    static bool IsChinese(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        bool hasHan = false;
        foreach (char ch in text)
        {
            if (ch is >= '\u3040' and <= '\u30FF') return false;
            if (ch is (>= '\u3400' and <= '\u9FFF') or (>= '\uF900' and <= '\uFAFF')) hasHan = true;
        }
        return hasHan;
    }

    static string SelectionName(int index, bool chinese)
    {
        string suffix = "";
        do
        {
            suffix = (char)('A' + index % 26) + suffix;
            index = index / 26 - 1;
        } while (index >= 0);
        return (chinese ? "區域 " : "Region ") + suffix;
    }

    public Roi Selection(string session, string reference, int? revision = null, bool confirmed = true)
    {
        Require(session);
        var candidates = store.List<Roi>(session, "roi").Where(r => !r.Deleted &&
            (r.Id == reference || r.Code.Equals(reference, StringComparison.OrdinalIgnoreCase) ||
             r.Name.Equals(reference, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (candidates.Length != 1)
            throw new PluginException("selection_ambiguous", "Choose one selection by its exact name or ID.");
        var roi = candidates[0];
        if (revision is not null && roi.Revision != revision)
            throw new PluginException("stale_revision", "The selection changed. Read its latest revision.");
        if (confirmed && !roi.Confirmed)
            throw new PluginException("roi_confirmation_required", "This selection is still a draft.");
        return roi;
    }

    public Roi[] Confirm(string session, RoiRevision[] revisions)
    {
        lock (gate)
        {
            Require(session);
            var rois = revisions.Select(revision =>
                FindRevision(session, revision) with { ConfirmedRevision = revision.Revision }).ToArray();
            store.PutMany(session, "roi", rois.Select(r => (r.Id, r)));
            return rois;
        }
    }

    public void Delete(string session, RoiRevision revision)
    {
        lock (gate)
        {
            Require(session);
            var roi = FindRevision(session, revision) with { Deleted = true, Revision = revision.Revision + 1 };
            store.Put(session, "roi", roi.Id, roi);
        }
    }

    Roi FindRevision(string session, RoiRevision revision)
    {
        var roi = store.Get<Roi>(session, "roi", revision.Id);
        if (roi is null || roi.Deleted)
            throw new PluginException("not_found", "ROI not in this session.");
        if (roi.Revision != revision.Revision)
            throw new PluginException("stale_revision", "The ROI changed. Reload the workbench before retrying.");
        return roi;
    }

    public Run GetRun(string session, string run)
    {
        Require(session);
        var value = store.Get<Run>(session, "run", run) ?? throw new PluginException("not_found", "Run not in this session.");
        if (value.Result.State == "running" && !active.ContainsKey(run) && !ExecutionInProgress())
        {
            value = value with { Result = new("failed", "server_interrupted", "The server stopped before the run finished.") };
            store.Put(session, "run", value.Id, value);
        }
        return value;
    }

    public Run Start(string session, string? imageId, string engine, string kind, string? script,
        string[]? templates, string[]? search, string[]? exclude, ShapeOptions? shape,
        Output[]? outputs, JsonElement? parameters, ScriptDependency[]? dependencies, int timeout,
        JobInput[]? inputs = null, SelectionBinding[]? bindings = null, string? scriptVersionId = null, bool prepareOnly = false,
        RunSubmission? submission = null, string variant = "auto")
    {
        lock (gate)
        {
            Require(session);
            if (engine is not ("hscript" or "hdev"))
                throw new PluginException("engine_unsupported", "Choose hscript or hdev.");
            if (variant is not ("auto" or "standard" or "xl"))
                throw new PluginException("invalid_variant", "Choose auto, standard, or xl.");
            if (kind is not ("matching" or "script") || timeout is < 1 or > 3600)
                throw new PluginException("invalid_run", "Choose matching or script, and a timeout between 1 and 3600 seconds.");

            var image = imageId is null ? null : Image(session, imageId);
            string program = "program." + engine;
            if (kind == "matching" && script is null)
                script = Template("matching", engine);
            if (string.IsNullOrWhiteSpace(script))
                throw new PluginException("invalid_script", "Provide the native script or choose the matching template.");
            dependencies ??= [];
            outputs ??= [];
            ValidateFiles(program, dependencies, outputs);
            var reservedInputs = new HashSet<string>((inputs ?? []).Select(i => i.File), StringComparer.OrdinalIgnoreCase);
            foreach (string name in dependencies.Select(d => d.Name).Concat(outputs.Select(o => o.Name)))
                if (reservedInputs.Contains(name) || name.StartsWith("binding-", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("input-", StringComparison.OrdinalIgnoreCase))
                    throw new PluginException("invalid_output", "Input snapshots and generated binding files are reserved.");

            var rois = store.List<Roi>(session, "roi").Where(r => !r.Deleted).ToArray();
            Roi[] golden = Resolve(rois, templates, "template");
            Roi[] include = Resolve(rois, search, "search");
            Roi[] omit = Resolve(rois, exclude, "exclude");
            if (kind == "matching" && (image is null || golden.Length == 0))
                throw new PluginException("golden_required", "Choose at least one confirmed template ROI by its exact code.");
            if (kind == "matching" && golden.Any(r => r.Geometry.Shape is not ("rectangle" or "rotated_rectangle")))
                throw new PluginException("invalid_template", "The bundled matching example uses rectangular template selections. Use a native script for other template geometry.");
            if (kind == "matching" && include.Concat(omit).Any(r => r.ImageId != imageId))
                throw new PluginException("invalid_search_image", "Search and exclusion selections must belong to the search image.");
            shape ??= new();
            if (kind == "matching" && (!InUnit(shape.MinScore) || !InUnit(shape.MaxOverlap) ||
                shape.Contrast is < 1 or > 255 || shape.MinContrast < 1 || shape.MinContrast > shape.Contrast || shape.DarkThreshold is < 1 or > 255))
                throw new PluginException("invalid_parameters", "Check score and overlap (0–1) and the contrast parameters.");

            bool needsXl = (image is not null && NeedsXl(image)) ||
                (inputs ?? []).Any(i => i.ImageInfo is not null && NeedsXl(i.ImageInfo)) ||
                golden.Any(r => NeedsXl(Image(session, r.ImageId)));
            string resolvedVariant = variant == "auto" ? (needsXl ? "xl" : "standard") : variant;
            if (resolvedVariant == "xl")
            {
                if (engine == "hscript")
                    throw new PluginException("xl_hscript_unsupported",
                        "HALCON 26.11 XL supports HDevelop (.hdev) only; MVTec does not provide an XL build of HScriptEngine. Switch this task to HDevelop (.hdev) to process >32768 px images or XL runs.");
                if (!WorkerClient.HasXlWorker)
                    throw new PluginException("xl_worker_missing", "HALCON XL worker binary (HalconPlugin.WorkerXL.exe) was not found.");
            }
            bool allowAutoXlFallback = variant == "auto" && resolvedVariant == "standard" && engine == "hdev" && WorkerClient.HasXlWorker;

            string id = Contract.Id();
            string directory = store.RunDirectory(session, id);
            var lease = AcquireExecution();
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, program), script);
                foreach (var dependency in dependencies)
                    File.WriteAllText(Path.Combine(directory, dependency.Name), dependency.Text);
                string? inputName = image is null ? null : inputs?.FirstOrDefault(i => i.ImageInfo?.Id == image.Id)?.File ?? OriginalName(image.Name);
                if (image is not null && !(inputs ?? []).Any(i => i.File == inputName))
                    File.Copy(Path.Combine(store.ImageDirectory(session, image.Id), OriginalName(image.Name)), Path.Combine(directory, inputName!));
                foreach (var input in inputs ?? [])
                {
                    string source = input.Kind == "image" ?
                        Path.Combine(store.ImageDirectory(session, input.ImageInfo!.Id), OriginalName(input.ImageInfo.Name)) :
                        ResolveInputFile(session, input);
                    File.Copy(source, Path.Combine(directory, Contract.Leaf(input.File)));
                }
                foreach (var template in golden.Where(r => r.ImageId != imageId))
                {
                    var reference = Image(session, template.ImageId);
                    string filename = "reference-" + reference.Id + Path.GetExtension(OriginalName(reference.Name));
                    File.Copy(Path.Combine(store.ImageDirectory(session, reference.Id), OriginalName(reference.Name)),
                        Path.Combine(directory, filename), overwrite: true);
                }
                string scriptHash = Contract.Hash(Path.Combine(directory, program));
                var existing = store.List<ModelSnapshot>(session, "model");
                ModelSnapshot[] models = kind == "matching" ? golden.Select(r =>
                {
                    string keyData = JsonSerializer.Serialize(new { engine, scriptHash, dependencies, image!.Sha256,
                        ReferenceHash = Image(session, r.ImageId).Sha256,
                        Roi = r.Id, r.Revision, shape.Contrast, shape.MinContrast }, Contract.Json);
                    string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(keyData)));
                    var m = existing.FirstOrDefault(m => m.TrainingKey == key && !m.Stale);
                    if (m is not null && File.Exists(ModelPath(session, m.Id)))
                    {
                        File.Copy(ModelPath(session, m.Id), Path.Combine(directory, m.Id + ".shm"));
                        return m;
                    }
                    return new ModelSnapshot(Contract.Id(), engine, r.ImageId, r.Id, r.Revision, key);
                }).ToArray() : [];
                var job = new Job(Contract.Version, id, kind, engine, program, inputName, image, golden, include, omit,
                    shape, models, outputs, parameters, dependencies.Select(d => d.Name).ToArray(), scriptHash, timeout,
                    inputs, bindings, scriptVersionId, Variant: resolvedVariant);
                Contract.Write(Path.Combine(directory, "project.json"), job);
                var run = new Run(id, session, DateTimeOffset.UtcNow, job, new("running"));
                if (submission is null) store.Put(session, "run", id, run);
                else store.PutObjects(session, [("run", id, run),
                    ("run_submission", submission.Id, submission with { RunId = id })]);
                var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
                active.TryAdd(id, cancel);
                _ = Finish(run, directory, cancel, lease, prepareOnly, allowAutoXlFallback);
                return run;
            }
            catch
            {
                lease.Dispose();
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
                throw;
            }
        }
    }

    string ResolveInputFile(string session, JobInput input)
    {
        var asset = store.Get<FileAsset>(session, "asset", Store.Id(input.SourceId!)) ??
            throw new PluginException("not_found", "Input asset not in this task.");
        if (asset.Sha256 != input.Sha256)
            throw new PluginException("input_changed", "The saved input file changed.");
        return Path.Combine(store.Workspace(session), "assets", Store.Id(asset.Id), Contract.Leaf(asset.File));
    }

    static bool InUnit(double value) => double.IsFinite(value) && value is >= 0 and <= 1;

    static void ValidateFiles(string scriptName, ScriptDependency[] dependencies, Output[] outputs)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { scriptName, "project.json", "image.tup",
            "golden.tup", "shape.tup", "parameters.json", "references.json", "replay-result.json", "result.json" };
        foreach (var file in dependencies)
            if (!names.Add(Contract.Leaf(file.Name)) || file.Name.StartsWith("input.", StringComparison.OrdinalIgnoreCase))
                throw new PluginException("invalid_dependency", "Dependency names must be unique and outside the reserved job files.");
        foreach (var output in outputs)
            if (!names.Add(Contract.Leaf(output.Name)) || output.Name.StartsWith("input.", StringComparison.OrdinalIgnoreCase) ||
                output.Type is not ("tuple" or "series" or "image" or "region" or "xld" or "model" or "file") ||
                (output.Type is "tuple" or "series" && !output.Name.EndsWith(".tup", StringComparison.OrdinalIgnoreCase)))
                throw new PluginException("invalid_output", "Choose distinct output file names and a supported output type.");
    }

    static Roi[] Resolve(Roi[] rois, string[]? identifiers, string role)
    {
        if (identifiers is null)
            return [];
        return identifiers.Distinct(StringComparer.OrdinalIgnoreCase).Select(reference =>
        {
            var matches = rois.Where(r => string.Equals(r.Code, reference, StringComparison.OrdinalIgnoreCase) ||
                r.Id == reference || string.Equals(r.Name, reference, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 1)
                throw new PluginException("selection_ambiguous", "This name identifies multiple selections. Choose an exact code or ID.");
            var r = matches.SingleOrDefault();
            if (r is null || !r.Confirmed)
            {
                string candidates = string.Join(", ", rois.Where(r => r.Role == role)
                    .Select(r => $"{r.Code} 「{r.Name}」 r{r.Revision} ({(r.Confirmed ? "confirmed" : "draft")})"));
                throw new PluginException("roi_confirmation_required",
                    $"Choose a confirmed {role} ROI by its exact code. Candidates: {candidates}");
            }
            return r;
        }).ToArray();
    }

    FileStream AcquireExecution()
    {
        try { return new(Path.Combine(store.Root, "execution.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException e) { throw new PluginException("worker_busy", "An algorithm run is already in progress.", e); }
    }

    bool ExecutionInProgress()
    {
        try { using var lease = AcquireExecution(); return false; }
        catch (PluginException) { return true; }
    }

    string ModelPath(string session, string id) => Path.Combine(store.Workspace(session), "models", Store.Id(id) + ".shm");

    static bool NeedsXl(ImageInfo image) =>
        image.RequiresXl || image.Width > WorkerClient.AutoXlThreshold || image.Height > WorkerClient.AutoXlThreshold;

    async Task Finish(Run run, string directory, CancellationTokenSource cancel, FileStream lease, bool prepareOnly, bool allowAutoXlFallback = false)
    {
        try
        {
            JobResult result;
            var effectiveRun = run;
            try
            {
                var jobToRun = prepareOnly ? run.Input with { Kind = "prepare" } : run.Input;
                result = await workers.Execute(jobToRun, directory, cancel.Token);
                if (!prepareOnly && allowAutoXlFallback && WorkerClient.IsXlRequiredError(result))
                {
                    var xlJob = run.Input with { Variant = "xl" };
                    var xlResult = await workers.Execute(xlJob, directory, cancel.Token);
                    if (xlResult.State == "completed")
                    {
                        result = xlResult;
                        effectiveRun = run with { Input = xlJob };
                        Contract.Write(Path.Combine(directory, "project.json"), xlJob);
                    }
                }
                if (result.State == "completed")
                {
                    lock (gate)
                    {
                        foreach (var m in effectiveRun.Input.Models ?? [])
                        {
                            string destination = ModelPath(effectiveRun.SessionId, m.Id);
                            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                            if (!File.Exists(destination))
                                File.Copy(Path.Combine(directory, m.Id + ".shm"), destination);
                            var previous = store.List<ModelSnapshot>(effectiveRun.SessionId, "model")
                                .Where(p => p.Id != m.Id && p.Engine == m.Engine && p.RoiId == m.RoiId && !p.Stale)
                                .Select(p => (p.Id, p with { Stale = true }));
                            store.PutMany(effectiveRun.SessionId, "model", previous.Append((m.Id, m)));
                        }
                    }
                }
            }
            catch (Exception error)
            {
                result = new("failed", "worker_error", error.Message);
            }
            store.Put(effectiveRun.SessionId, "run", effectiveRun.Id, effectiveRun with { Result = result });
        }
        finally
        {
            lease.Dispose();
            active.TryRemove(run.Id, out _);
            cancel.Dispose();
        }
    }

    public Run Cancel(string session, string id)
    {
        var run = GetRun(session, id);
        if (active.TryGetValue(run.Id, out var cancel))
        {
            try { cancel.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        return run;
    }

    public Feedback AddFeedback(string session, string runId, string kind, string? detection, Geometry? area, string? note)
    {
        var run = GetRun(session, runId);
        if (run.Result.State != "completed" || run.Input.ImageInfo is null)
            throw new PluginException("feedback_unavailable", "Feedback requires a completed image run.");
        if (kind == "false_positive")
        {
            var data = (JsonElement)run.Result.Data!;
            if (!data.TryGetProperty("detections", out var matches) ||
                !matches.EnumerateArray().Any(d => d.GetProperty("detection_id").GetString() == detection))
                throw new PluginException("not_found", "Detection not in this run.");
            area = null;
        }
        else if (kind == "missed" && area is not null)
        {
            area.Validate(run.Input.ImageInfo.Width, run.Input.ImageInfo.Height);
            detection = null;
        }
        else
            throw new PluginException("invalid_feedback", "Select a detection or draw a missed area.");
        var feedback = new Feedback(Contract.Id(), runId, kind, detection, area, note);
        store.Put(session, "feedback", feedback.Id, feedback);
        return feedback;
    }

    public (Artifact Artifact, string Path) GetArtifact(string session, string runId, string name)
    {
        var run = GetRun(session, runId);
        var artifact = run.Result.Artifacts?.FirstOrDefault(a => a.Name == name) ??
            throw new PluginException("not_found", "Artifact not in this run.");
        string path = Path.Combine(store.RunDirectory(session, runId), Contract.Leaf(artifact.Name));
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new PluginException("forbidden", "Linked files cannot be returned as artifacts.");
        return (artifact, path);
    }

    public object Export(string session, string id)
    {
        var run = GetRun(session, id);
        if (run.Result.State != "completed")
            throw new PluginException("run_incomplete", "Export a completed run.");
        string source = store.RunDirectory(session, id);
        string exports = Path.Combine(store.Workspace(session), "exports");
        Directory.CreateDirectory(exports);
        string archive = Path.Combine(exports, $"{id}.zip");
        if (File.Exists(archive))
            return new { path = archive, sha256 = Contract.Hash(archive), run_id = id };

        string temporary = Path.Combine(exports, Contract.Id() + ".zip");
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                IEnumerable<string?> inputs = new[] { "project.json", run.Input.Script, run.Input.Image }
                    .Concat(run.Input.Dependencies ?? []).Concat(run.Input.Models?.Select(m => m.Id + ".shm") ?? [])
                    .Concat(run.Input.Inputs?.Select(i => i.File) ?? [])
                    .Concat(Directory.EnumerateFiles(source, "reference-*").Select(Path.GetFileName));
                foreach (string file in inputs.OfType<string>().Distinct())
                    zip.CreateEntryFromFile(Path.Combine(source, Contract.Leaf(file)), file);
                string runnerPath = WorkerClient.RunnerFor(run.Input.Variant);
                string runnerExe = Path.GetFileName(runnerPath);
                foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(runnerPath)!))
                    if (Path.GetExtension(file) is ".dll" or ".exe" or ".json")
                        zip.CreateEntryFromFile(file, "runner/" + Path.GetFileName(file));
                WriteEntry(zip, "result.json", JsonSerializer.Serialize(run.Result, Contract.Json));
                WriteEntry(zip, "version-lock.json", $$"""{"halcon_native":"26.11.1","halcon_managed":"26111.0.0","halcon_variant":"{{run.Input.Variant}}","dotnet":"10","platform":"win-x64"}""");
                WriteEntry(zip, "run.ps1", $$"""
                    $ErrorActionPreference = 'Stop'
                    & (Join-Path $PSScriptRoot 'runner/{{runnerExe}}') replay (Join-Path $PSScriptRoot 'project.json')
                    exit $LASTEXITCODE
                    """);
                WriteEntry(zip, "README.txt", $"Run .\\run.ps1 on Windows x64 with .NET 10 and licensed HALCON 26.11.1 ({run.Input.Variant}). Original image bytes are bundled. Results are written to replay-result.json.");
            }
            try { File.Move(temporary, archive); }
            catch (IOException) when (File.Exists(archive)) { }
        }
        finally { File.Delete(temporary); }
        return new { path = archive, sha256 = Contract.Hash(archive), run_id = id };
    }

    static void WriteEntry(ZipArchive zip, string file, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(file).Open());
        writer.Write(content);
    }

    public void Close(string session)
    {
        lock (gate)
        {
            var current = Require(session);
            foreach (var run in store.List<Run>(session, "run").Where(r => r.Result.State == "running"))
                Cancel(session, run.Id);
            store.Put(session, "session", session, current with { Closed = true });
        }
    }

    public static string Template(string name, string engine)
    {
        if (engine is not ("hscript" or "hdev") || name is not ("stats" or "matching" or "probe" or "parameterized"))
            throw new PluginException("not_found", "Template not found.");
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "templates", $"{name}.{engine}"));
    }

    static string Text(string value, int length)
    {
        value = value.Trim();
        if (value.Length == 0 || value.Length > length || value.Any(char.IsControl))
            throw new PluginException("invalid_name", $"Use a name of 1–{length} characters.");
        return value;
    }
}

file static class FileNames
{
    public static string SelectExtension(this string name) => Path.GetExtension(name).Length > 0 ?
        Path.GetExtension(name) : ".image";
}
