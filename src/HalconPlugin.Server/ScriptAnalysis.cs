using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HalconPlugin;

public record StepProbe(string Variable, string Type = "region", string? OverlayOn = null);

public sealed class ScriptAnalysis(Store store, Projects projects, TaskWorkspace tasks)
{
    static readonly HashSet<string> ControlFlowHeads = new(StringComparer.OrdinalIgnoreCase)
    {
        "if", "elseif", "else", "endif", "for", "endfor", "while", "endwhile", "repeat", "until",
        "switch", "case", "default", "endswitch", "try", "catch", "endtry", "break", "continue", "return", "stop"
    };

    static readonly Regex DependencyLiteral = new(
        @"'([^'\r\n]+\.(?:shm|ncm|hdl|hdvp|hobj|tup|cal|json|om3|dmc|gmm|mlp|svm|knn|ocr|omc|png|jpg|jpeg|bmp|tif|tiff))'",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Regex CallNameRegex = new(@"^\s*([a-zA-Z_][a-zA-Z0-9_]*)\s*\(", RegexOptions.Compiled);

    public async Task<object> ProfileScript(string session, string scriptVersionId, Output[] outputs,
        InputBinding[]? inputs = null, SelectionUse[]? selections = null, JsonElement? parameters = null,
        double? taktBudgetMs = null, int timeoutSeconds = 120, string variant = "auto",
        CancellationToken cancellation = default)
    {
        projects.Require(session);
        var version = tasks.Script(session, scriptVersionId);
        string scriptDir = Path.Combine(store.Workspace(session), "scripts", Store.Id(version.Id));
        string source = File.ReadAllText(Path.Combine(scriptDir, version.Name));

        var (instrumented, labels) = InstrumentForProfiling(version.Engine, source);
        var mergedOutputs = (outputs ?? [])
            .Append(new Output("__prof_ms.tup", "tuple"))
            .ToArray();

        var effectiveParams = Contract.MergeParameters(version.DefaultParameters, parameters);
        var prepared = PrepareInputs(session, inputs ?? []);
        var bound = (selections ?? []).Select(s =>
            new SelectionBinding(Contract.Leaf(s.Name), projects.Selection(session, s.SelectionId, s.Revision))).ToArray();
        var dependencies = version.Dependencies.Select(s => new ScriptDependency(s.Name, s.Text)).ToArray();
        var image = prepared.FirstOrDefault(i => i.ImageInfo is not null)?.ImageInfo;

        var run = projects.Start(session, image?.Id, version.Engine, "script", instrumented, null, null, null,
            null, mergedOutputs, effectiveParams, dependencies, timeoutSeconds, prepared, bound, version.Id, false, null, variant);
        var finished = await WaitForRun(session, run.Id, timeoutSeconds + 15, cancellation);
        if (finished.Result.State != "completed")
            throw new PluginException(finished.Result.Code ?? "profile_failed",
                finished.Result.Message ?? "Profiling run did not complete.");

        var data = JsonSerializer.SerializeToElement(finished.Result.Data, Contract.Json);
        double[] stageMs = [];
        if (data.TryGetProperty("__prof_ms.tup", out var profArr) && profArr.ValueKind == JsonValueKind.Array)
            stageMs = profArr.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0.0).ToArray();

        double sumMs = stageMs.Sum();
        var stages = new List<object>();
        for (int i = 0; i < Math.Min(labels.Count, stageMs.Length); i++)
        {
            double ms = Math.Round(stageMs[i], 3);
            double pct = sumMs > 0 ? Math.Round(stageMs[i] / sumMs * 100.0, 1) : 0;
            stages.Add(new { index = i + 1, statement = labels[i].Statement, line = labels[i].Line, elapsed_ms = ms, share_pct = pct });
        }

        var bottlenecks = stages
            .OrderByDescending(s => (double)s.GetType().GetProperty("elapsed_ms")!.GetValue(s)!)
            .Take(8)
            .ToArray();

        JsonElement? workerProfile = data.TryGetProperty("_profile", out var wp) ? wp : null;
        double scriptMs = workerProfile?.TryGetProperty("script_ms", out var sm) == true ? sm.GetDouble() : Math.Round(sumMs, 2);
        double? peakMb = workerProfile?.TryGetProperty("peak_memory_mb", out var pm) == true ? pm.GetDouble() : null;
        bool? meetsTakt = taktBudgetMs is > 0 ? scriptMs <= taktBudgetMs.Value : null;

        var hints = BuildOptimizationHints(labels, stageMs, sumMs);
        return new
        {
            run_id = finished.Id,
            script_version_id = version.Id,
            engine = version.Engine,
            variant = finished.Input.Variant,
            script_ms = scriptMs,
            instrumented_sum_ms = Math.Round(sumMs, 2),
            peak_memory_mb = peakMb,
            takt_budget_ms = taktBudgetMs,
            meets_takt_budget = meetsTakt,
            worker_profile = workerProfile,
            bottlenecks,
            stages,
            optimization_hints = hints
        };
    }

    public object ImportScript(string session, string path, string? name = null, bool autoImportDependencies = true)
    {
        projects.Require(session);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new PluginException("invalid_path", "Provide an absolute local path to an existing .hdev or .hscript file.");
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new PluginException("not_found", $"Script file not found: {fullPath}");

        string ext = Path.GetExtension(fullPath).TrimStart('.').ToLowerInvariant();
        if (ext is not ("hdev" or "hscript"))
            throw new PluginException("invalid_script", "Only native .hdev or .hscript files can be imported.");

        string source = File.ReadAllText(fullPath);
        string scriptName = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(fullPath) : Contract.Leaf(name);
        if (!scriptName.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase))
            scriptName += "." + ext;

        string sourceDir = Path.GetDirectoryName(fullPath)!;
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in DependencyLiteral.Matches(source))
        {
            string val = m.Groups[1].Value;
            if (!val.Equals("parameters.json", StringComparison.OrdinalIgnoreCase) &&
                !val.Equals("inputs.tup", StringComparison.OrdinalIgnoreCase) &&
                !val.Equals("image.tup", StringComparison.OrdinalIgnoreCase))
                referenced.Add(val);
        }

        // Also detect external .hdvp procedures referenced in HDevelop XML or sibling folder.
        var procDeps = new List<SourceFile>();
        var foundAssets = new List<object>();
        var missingDeps = new List<string>();

        if (autoImportDependencies)
        {
            foreach (string dep in referenced)
            {
                string candidate = Path.IsPathFullyQualified(dep) ? dep : Path.Combine(sourceDir, dep);
                if (!File.Exists(candidate))
                {
                    missingDeps.Add(dep);
                    continue;
                }
                string depExt = Path.GetExtension(candidate).ToLowerInvariant();
                if (depExt == ".hdvp")
                {
                    procDeps.Add(new SourceFile(Path.GetFileName(candidate), File.ReadAllText(candidate)));
                    foundAssets.Add(new { name = dep, kind = "procedure", path = candidate });
                }
                else
                {
                    var asset = tasks.ImportFile(session, candidate, "imported_dependency");
                    foundAssets.Add(new { name = dep, kind = "asset", asset_id = asset.Id, path = candidate });
                }
            }
            // Auto-include any sibling .hdvp files in the same directory as the imported .hdev
            if (ext == "hdev")
            {
                foreach (string hdvp in Directory.EnumerateFiles(sourceDir, "*.hdvp", SearchOption.TopDirectoryOnly))
                {
                    string leaf = Path.GetFileName(hdvp);
                    if (procDeps.Any(p => p.Name.Equals(leaf, StringComparison.OrdinalIgnoreCase))) continue;
                    procDeps.Add(new SourceFile(leaf, File.ReadAllText(hdvp)));
                    foundAssets.Add(new { name = leaf, kind = "sibling_procedure", path = hdvp });
                }
            }
        }

        var version = tasks.SaveScript(session, ext, scriptName, source, procDeps.ToArray(),
            $"Imported existing {ext} script: {Path.GetFileName(fullPath)}", "native");

        return new
        {
            script_version = version,
            imported_from = fullPath,
            line_count = source.Split('\n').Length,
            referenced_files = referenced.OrderBy(s => s).ToArray(),
            found_dependencies = foundAssets,
            missing_dependencies = missingDeps.OrderBy(s => s).ToArray()
        };
    }

    public async Task<object> InspectSteps(string session, string scriptVersionId, StepProbe[] probes,
        InputBinding[]? inputs = null, SelectionUse[]? selections = null, JsonElement? parameters = null,
        Output[]? extraOutputs = null, int timeoutSeconds = 120, string variant = "auto",
        CancellationToken cancellation = default)
    {
        projects.Require(session);
        if (probes is null || probes.Length == 0)
            throw new PluginException("invalid_probes", "Specify at least one iconic variable to inspect.");
        var version = tasks.Script(session, scriptVersionId);
        string scriptDir = Path.Combine(store.Workspace(session), "scripts", Store.Id(version.Id));
        string source = File.ReadAllText(Path.Combine(scriptDir, version.Name));

        var probeOutputs = new List<Output>(extraOutputs ?? []);
        var effectiveInputs = inputs ?? [];
        string? defaultOverlay = effectiveInputs.FirstOrDefault(i => i.Kind == "image")?.Name;
        var probeMeta = new List<(StepProbe Probe, string ArtifactName, string CountName)>();

        for (int i = 0; i < probes.Length; i++)
        {
            var p = probes[i];
            if (string.IsNullOrWhiteSpace(p.Variable) || !Regex.IsMatch(p.Variable, @"^[A-Za-z_][A-Za-z0-9_]*$"))
                throw new PluginException("invalid_probes", $"Invalid HALCON variable name '{p.Variable}'.");
            string type = (p.Type ?? "region").Trim().ToLowerInvariant();
            if (type is not ("region" or "xld" or "image"))
                throw new PluginException("invalid_probes", "Probe type must be 'region', 'xld', or 'image'.");
            string artifact = type == "image" ? $"__step_{i + 1}_{p.Variable}.png" : $"__step_{i + 1}_{p.Variable}.hobj";
            string countFile = $"__step_{i + 1}_{p.Variable}_count.tup";
            probeMeta.Add((p with { Type = type }, artifact, countFile));
            probeOutputs.Add(new Output(artifact, type, OverlayOn: type == "image" ? null : (p.OverlayOn ?? defaultOverlay)));
            probeOutputs.Add(new Output(countFile, "tuple"));
        }

        string instrumented = InstrumentForStepSnapshots(version.Engine, source, probeMeta);
        var effectiveParams = Contract.MergeParameters(version.DefaultParameters, parameters);
        var prepared = PrepareInputs(session, effectiveInputs);
        var bound = (selections ?? []).Select(s =>
            new SelectionBinding(Contract.Leaf(s.Name), projects.Selection(session, s.SelectionId, s.Revision))).ToArray();
        var dependencies = version.Dependencies.Select(s => new ScriptDependency(s.Name, s.Text)).ToArray();
        var image = prepared.FirstOrDefault(i => i.ImageInfo is not null)?.ImageInfo;

        var run = projects.Start(session, image?.Id, version.Engine, "script", instrumented, null, null, null,
            null, probeOutputs.ToArray(), effectiveParams, dependencies, timeoutSeconds, prepared, bound, version.Id, false, null, variant);
        var finished = await WaitForRun(session, run.Id, timeoutSeconds + 15, cancellation);

        var data = finished.Result.Data is not null ? JsonSerializer.SerializeToElement(finished.Result.Data, Contract.Json) : default;
        var steps = probeMeta.Select((m, idx) =>
        {
            int? count = null;
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty(m.CountName, out var cArr) &&
                cArr.ValueKind == JsonValueKind.Array && cArr.GetArrayLength() > 0 && cArr[0].ValueKind == JsonValueKind.Number)
                count = cArr[0].GetInt32();
            var preview = (finished.Result.Artifacts ?? []).FirstOrDefault(a => a.Kind == "preview" && a.Source == m.ArtifactName);
            return new
            {
                step = idx + 1,
                variable = m.Probe.Variable,
                type = m.Probe.Type,
                object_count = count,
                artifact = m.ArtifactName,
                preview_artifact = preview?.Name
            };
        }).ToArray();

        return new
        {
            run_id = finished.Id,
            state = finished.Result.State,
            code = finished.Result.Code,
            message = finished.Result.Message,
            steps,
            artifacts = finished.Result.Artifacts
        };
    }

    static (string Instrumented, List<(int Line, string Statement)> Labels) InstrumentForProfiling(string engine, string source)
    {
        var labels = new List<(int Line, string Statement)>();
        if (engine == "hdev")
        {
            var doc = XDocument.Parse(source, LoadOptions.PreserveWhitespace);
            var body = doc.Root?.Elements("procedure").FirstOrDefault(p => (string?)p.Attribute("name") == "main")?.Element("body")
                ?? throw new PluginException("invalid_script", "Missing main procedure body in HDevelop script.");
            var newNodes = new List<XNode> { new XElement("l", "__ProfMs := []") };
            int depth = 0, lineNum = 0;
            foreach (var node in body.Nodes())
            {
                if (node is XElement el && el.Name == "l")
                {
                    lineNum++;
                    string stmt = el.Value.Trim();
                    string head = ExtractHead(stmt);
                    bool isCloser = head is "endif" or "endfor" or "endwhile" or "until" or "endswitch" or "endtry" or "else" or "elseif" or "catch" or "case" or "default";
                    bool isOpener = head is "if" or "for" or "while" or "repeat" or "switch" or "try";
                    if (isCloser) depth = Math.Max(0, depth - 1);
                    bool canTime = depth == 0 && !string.IsNullOrWhiteSpace(stmt) && !stmt.StartsWith('*') &&
                        !ControlFlowHeads.Contains(head) && !stmt.StartsWith("write_tuple", StringComparison.OrdinalIgnoreCase);
                    if (canTime)
                    {
                        labels.Add((lineNum, stmt.Length > 100 ? stmt[..100] + "…" : stmt));
                        newNodes.Add(new XElement("l", "count_seconds (__ProfT0)"));
                        newNodes.Add(new XElement(el));
                        newNodes.Add(new XElement("l", "count_seconds (__ProfT1)"));
                        newNodes.Add(new XElement("l", "__ProfMs := [__ProfMs, (__ProfT1 - __ProfT0) * 1000.0]"));
                    }
                    else
                    {
                        newNodes.Add(new XElement(el));
                    }
                    if (isOpener || head is "else" or "elseif" or "catch") depth++;
                }
                else
                {
                    newNodes.Add(node);
                }
            }
            newNodes.Add(new XElement("l", "write_tuple (__ProfMs, '__prof_ms.tup')"));
            body.ReplaceNodes(newNodes);
            return (doc.ToString(SaveOptions.DisableFormatting), labels);
        }
        else
        {
            // HScript: wrap top-level statements inside main or top-level block
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var output = new List<string> { "__ProfMs := []" };
            int depth = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i], stmt = raw.Trim();
                string head = ExtractHead(stmt);
                if (stmt.Contains('}')) depth = Math.Max(0, depth - stmt.Count(c => c == '}'));
                bool canTime = depth == 0 && !string.IsNullOrWhiteSpace(stmt) && !stmt.StartsWith("//") && !stmt.StartsWith('#') &&
                    !stmt.StartsWith("import ") && !stmt.StartsWith("proc ") && !ControlFlowHeads.Contains(head) &&
                    !stmt.EndsWith('{') && !stmt.StartsWith('}') && stmt.Contains('(');
                if (canTime)
                {
                    labels.Add((i + 1, stmt.Length > 100 ? stmt[..100] + "…" : stmt));
                    output.Add("__ProfT0 := count_seconds()");
                    output.Add(raw);
                    output.Add("__ProfT1 := count_seconds()");
                    output.Add("__ProfMs := [__ProfMs, (__ProfT1 - __ProfT0) * 1000.0]");
                }
                else
                {
                    output.Add(raw);
                }
                if (stmt.Contains('{')) depth += stmt.Count(c => c == '{');
            }
            output.Add("write_tuple(__ProfMs, '__prof_ms.tup')");
            return (string.Join('\n', output), labels);
        }
    }

    static string InstrumentForStepSnapshots(string engine, string source,
        List<(StepProbe Probe, string ArtifactName, string CountName)> probes)
    {
        if (engine == "hdev")
        {
            var doc = XDocument.Parse(source, LoadOptions.PreserveWhitespace);
            var body = doc.Root?.Elements("procedure").FirstOrDefault(p => (string?)p.Attribute("name") == "main")?.Element("body")
                ?? throw new PluginException("invalid_script", "Missing main procedure body in HDevelop script.");
            foreach (var (probe, artifact, countFile) in probes)
            {
                body.Add(new XElement("l", "try"));
                body.Add(new XElement("l", $"    count_obj ({probe.Variable}, __StepCount)"));
                body.Add(new XElement("l", $"    write_tuple (__StepCount, '{countFile}')"));
                if (probe.Type == "image")
                    body.Add(new XElement("l", $"    write_image ({probe.Variable}, 'png', 0, '{artifact}')"));
                else
                    body.Add(new XElement("l", $"    write_object ({probe.Variable}, '{artifact}')"));
                body.Add(new XElement("l", "catch (__StepErr)"));
                body.Add(new XElement("l", $"    write_tuple ([-1], '{countFile}')"));
                body.Add(new XElement("l", "endtry"));
            }
            return doc.ToString(SaveOptions.DisableFormatting);
        }
        else
        {
            var sb = new System.Text.StringBuilder(source.TrimEnd());
            sb.AppendLine();
            foreach (var (probe, artifact, countFile) in probes)
            {
                sb.AppendLine("try {");
                sb.AppendLine($"    __StepCount := count_obj({probe.Variable})");
                sb.AppendLine($"    write_tuple(__StepCount, '{countFile}')");
                if (probe.Type == "image")
                    sb.AppendLine($"    write_image({probe.Variable}, 'png', 0, '{artifact}')");
                else
                    sb.AppendLine($"    write_object({probe.Variable}, '{artifact}')");
                sb.AppendLine("} catch (__StepErr) {");
                sb.AppendLine($"    write_tuple([-1], '{countFile}')");
                sb.AppendLine("}");
            }
            return sb.ToString();
        }
    }

    static string ExtractHead(string stmt)
    {
        if (string.IsNullOrWhiteSpace(stmt)) return "";
        int i = 0;
        while (i < stmt.Length && (char.IsLetterOrDigit(stmt[i]) || stmt[i] == '_')) i++;
        return i > 0 ? stmt[..i] : "";
    }

    static string[] BuildOptimizationHints(List<(int Line, string Statement)> labels, double[] ms, double total)
    {
        if (total <= 0) return [];
        var hints = new List<string>();
        for (int i = 0; i < Math.Min(labels.Count, ms.Length); i++)
        {
            double share = ms[i] / total;
            if (share < 0.2) continue;
            string stmt = labels[i].Statement;
            string op = CallNameRegex.Match(stmt).Groups[1].Value.ToLowerInvariant();
            string? tip = op switch
            {
                "fft_generic" or "rft_generic" or "convol_fft" =>
                    $"'{op}' accounts for {share:P0} ({ms[i]:F1} ms): consider downscaling (zoom_image_factor), restricting ROI with reduce_domain, or precomputing FFT filter images once.",
                "create_shape_model" or "create_scaled_shape_model" or "create_ncc_model" =>
                    $"'{op}' accounts for {share:P0} ({ms[i]:F1} ms): train offline and load a cached .shm/.ncm file at runtime instead of recreating every frame.",
                "mean_image" or "gauss_filter" or "median_image" or "binomial_filter" =>
                    $"'{op}' accounts for {share:P0} ({ms[i]:F1} ms): apply reduce_domain first or reduce mask size / run on a downsampled pyramid.",
                "find_shape_model" or "find_scaled_shape_model" =>
                    $"'{op}' accounts for {share:P0} ({ms[i]:F1} ms): narrow search ROI, increase Greediness (0.8–0.9), or raise NumLevels.",
                "photometric_stereo" =>
                    $"'{op}' accounts for {share:P0} ({ms[i]:F1} ms): crop to the inspection ROI before photometric_stereo to cut per-pixel gradient work.",
                _ when share >= 0.4 =>
                    $"Line {labels[i].Line} ('{stmt}') takes {share:P0} ({ms[i]:F1} ms) of total script time — primary optimization target.",
                _ => null
            };
            if (tip is not null) hints.Add(tip);
        }
        return hints.ToArray();
    }

    JobInput[] PrepareInputs(string session, InputBinding[] inputs)
    {
        var prepared = new List<JobInput>();
        foreach (var binding in inputs)
        {
            string name = Contract.Leaf(binding.Name);
            if (binding.Kind == "image")
            {
                var img = projects.Image(session, binding.Id);
                prepared.Add(new(name, "image", "asset-" + name + Path.GetExtension(img.Name), img.Sha256, img));
            }
            else if (binding.Kind == "file")
            {
                var asset = store.Get<FileAsset>(session, "asset", binding.Id)
                    ?? throw new PluginException("not_found", "File asset not in this task.");
                prepared.Add(new(name, "file", "asset-" + name + Path.GetExtension(asset.File), asset.Sha256, SourceId: asset.Id));
            }
        }
        return prepared.ToArray();
    }

    async Task<Run> WaitForRun(string session, string runId, int waitSeconds, CancellationToken cancellation)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(10, waitSeconds));
        while (true)
        {
            var run = projects.GetRun(session, runId);
            if (run.Result.State is not ("running" or "queued")) return run;
            if (DateTimeOffset.UtcNow >= deadline) return run;
            await Task.Delay(80, cancellation);
        }
    }
}
