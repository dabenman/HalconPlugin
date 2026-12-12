using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HalconPlugin;

public sealed class BatchRunner(Store store, Projects projects, TaskWorkspace tasks)
{
    const int MaxBatchItems = 200;
    const int MaxSweepCombinations = 36;

    public async Task<BatchEvaluationResult> RunBatch(
        string session,
        string scriptVersionId,
        string imageInputName,
        BatchItem[] items,
        Output[] outputs,
        string metricOutput,
        double ngThreshold = 1,
        string ngDirection = "gte",
        InputBinding[]? extraInputs = null,
        SelectionUse[]? selections = null,
        JsonElement? parameters = null,
        int timeoutSeconds = 120,
        int maxParallelism = 2,
        string variant = "auto",
        CancellationToken cancellation = default)
    {
        projects.Require(session);
        var version = tasks.Script(session, scriptVersionId);
        Contract.Leaf(imageInputName);
        if (items is null || items.Length == 0)
            throw new PluginException("invalid_batch", "Provide at least one image item for batch evaluation.");
        if (items.Length > MaxBatchItems)
            throw new PluginException("invalid_batch", $"Batch evaluation supports at most {MaxBatchItems} images per call.");
        if (string.IsNullOrWhiteSpace(metricOutput))
            throw new PluginException("invalid_criteria", "Specify metricOutput (a declared tuple or region/xld output name).");
        if (!double.IsFinite(ngThreshold))
            throw new PluginException("invalid_criteria", "ngThreshold must be a finite number.");
        string dir = NormalizeDirection(ngDirection);
        var effectiveParams = Contract.MergeParameters(version.DefaultParameters, parameters);

        // Validate all image IDs and expected labels upfront before launching any worker.
        var normalizedItems = new (BatchItem Item, ImageInfo Image, string? Expected)[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            var img = projects.Image(session, items[i].ImageId);
            string? expected = NormalizeExpected(items[i].Expected);
            normalizedItems[i] = (items[i], img, expected);
        }

        // Projects enforces a single active run per session (and HALCON runtime licenses
        // are typically single-seat), so execute sequentially within the session.
        _ = maxParallelism;
        var outcomes = new BatchItemOutcome[normalizedItems.Length];

        for (int index = 0; index < normalizedItems.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            var (item, img, expected) = normalizedItems[index];
            var inputs = new List<InputBinding> { new(imageInputName, "image", img.Id) };
            if (extraInputs is { Length: > 0 })
                inputs.AddRange(extraInputs.Where(e => !e.Name.Equals(imageInputName, StringComparison.OrdinalIgnoreCase)));

            var sw = Stopwatch.StartNew();
            var run = tasks.Run(session, scriptVersionId, inputs.ToArray(), selections, effectiveParams, outputs,
                timeoutSeconds, prepareOnly: false, requestId: null, variant: variant);
            var finished = await WaitForRun(session, run.Id, timeoutSeconds + 15, cancellation);
            sw.Stop();

            if (finished.Result.State != "completed")
            {
                outcomes[index] = new BatchItemOutcome(img.Id, img.Name, item.Label, finished.Id, finished.Result.State,
                    expected, null, "error", null, sw.ElapsedMilliseconds,
                    finished.Result.Message ?? finished.Result.Code ?? "Run did not complete.");
                continue;
            }

            double? metric = ExtractMetric(finished.Result.Data, metricOutput);
            if (metric is null || !double.IsFinite(metric.Value))
            {
                outcomes[index] = new BatchItemOutcome(img.Id, img.Name, item.Label, finished.Id, finished.Result.State,
                    expected, null, "error", null, sw.ElapsedMilliseconds,
                    $"Could not extract numeric metric from output '{metricOutput}'.");
                continue;
            }

            bool isNg = EvaluateNg(metric.Value, ngThreshold, dir);
            string predicted = isNg ? "ng" : "ok";
            string outcome = expected switch
            {
                "ng" when isNg => "tp",
                "ng" => "fn",
                "ok" when isNg => "fp",
                "ok" => "tn",
                _ => "unlabeled"
            };
            outcomes[index] = new BatchItemOutcome(img.Id, img.Name, item.Label, finished.Id, finished.Result.State,
                expected, predicted, outcome, Math.Round(metric.Value, 6), sw.ElapsedMilliseconds);
        }

        var matrix = BuildConfusionMatrix(outcomes);
        var timings = outcomes.Select(o => o.ElapsedMs).OrderBy(t => t).ToArray();
        double avgMs = timings.Length > 0 ? Math.Round(timings.Average(), 1) : 0;
        long maxMs = timings.Length > 0 ? timings[^1] : 0;
        long p95Ms = timings.Length > 0 ? timings[(int)Math.Clamp(Math.Ceiling(timings.Length * 0.95) - 1, 0, timings.Length - 1)] : 0;
        int completed = outcomes.Count(o => o.State == "completed" && o.Outcome != "error");
        int failed = outcomes.Length - completed;

        // Worst cases: escapes (FN) first, then false positives (FP), then runtime errors — ready for review mode.
        var worst = outcomes
            .Where(o => o.Outcome is "fn" or "fp" or "error")
            .OrderBy(o => o.Outcome switch { "fn" => 0, "fp" => 1, _ => 2 })
            .ThenByDescending(o => o.MetricValue ?? 0)
            .Take(10)
            .ToArray();

        string batchId = Contract.Id();
        var result = new BatchEvaluationResult(batchId, session, scriptVersionId, effectiveParams,
            metricOutput, ngThreshold, dir, outcomes.Length, completed, failed,
            avgMs, maxMs, p95Ms, matrix, outcomes, worst, DateTimeOffset.UtcNow);
        store.Put(session, "batch", batchId, result);
        return result;
    }

    public async Task<ParameterSweepResult> SweepParameters(
        string session,
        string scriptVersionId,
        string imageInputName,
        BatchItem[] items,
        Output[] outputs,
        string metricOutput,
        ParameterSweepAxis[] axes,
        double ngThreshold = 1,
        string ngDirection = "gte",
        InputBinding[]? extraInputs = null,
        SelectionUse[]? selections = null,
        JsonElement? baseParameters = null,
        int timeoutSeconds = 120,
        int maxParallelism = 2,
        int maxCombinations = MaxSweepCombinations,
        string variant = "auto",
        CancellationToken cancellation = default)
    {
        projects.Require(session);
        var version = tasks.Script(session, scriptVersionId);
        if (axes is null || axes.Length == 0)
            throw new PluginException("invalid_sweep", "Provide at least one parameter sweep axis.");
        if (axes.Any(a => string.IsNullOrWhiteSpace(a.Name) || a.Values is null || a.Values.Length == 0))
            throw new PluginException("invalid_sweep", "Each sweep axis requires a non-empty parameter name and at least one candidate value.");
        int cap = Math.Clamp(maxCombinations, 1, MaxSweepCombinations);

        var grid = ExpandGrid(axes, cap);
        var effectiveBase = Contract.MergeParameters(version.DefaultParameters, baseParameters);
        var rawCandidates = new List<(int Index, int[] Coords, BatchEvaluationResult Batch, JsonElement Params)>(grid.Count);

        for (int i = 0; i < grid.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var (coords, overrides) = grid[i];
            var merged = Contract.MergeParameters(effectiveBase, overrides) ?? overrides;
            var batch = await RunBatch(session, scriptVersionId, imageInputName, items, outputs,
                metricOutput, ngThreshold, ngDirection, extraInputs, selections, merged,
                timeoutSeconds, maxParallelism, variant, cancellation);
            rawCandidates.Add((i, coords, batch, merged));
        }

        // Score each candidate: minimize FN (escapes) -> minimize FP (overkill) -> minimize errors -> minimize avg_ms.
        var ordered = rawCandidates
            .OrderBy(c => c.Batch.ConfusionMatrix.Fn)
            .ThenBy(c => c.Batch.ConfusionMatrix.Fp)
            .ThenBy(c => c.Batch.Failed)
            .ThenBy(c => c.Batch.AvgMs)
            .ToArray();

        var rankByIndex = new Dictionary<int, int>();
        for (int r = 0; r < ordered.Length; r++)
            rankByIndex[ordered[r].Index] = r + 1;

        // Pareto frontier on (recall ↑, 1 - overkill_rate ↑, -avg_ms ↑) -> equivalently (fn ↓, fp ↓, avg_ms ↓).
        var paretoIndices = new HashSet<int>();
        foreach (var a in rawCandidates)
        {
            bool dominated = rawCandidates.Any(b =>
                b.Index != a.Index &&
                b.Batch.ConfusionMatrix.Fn <= a.Batch.ConfusionMatrix.Fn &&
                b.Batch.ConfusionMatrix.Fp <= a.Batch.ConfusionMatrix.Fp &&
                b.Batch.Failed <= a.Batch.Failed &&
                b.Batch.AvgMs <= a.Batch.AvgMs &&
                (b.Batch.ConfusionMatrix.Fn < a.Batch.ConfusionMatrix.Fn ||
                 b.Batch.ConfusionMatrix.Fp < a.Batch.ConfusionMatrix.Fp ||
                 b.Batch.Failed < a.Batch.Failed ||
                 b.Batch.AvgMs < a.Batch.AvgMs));
            if (!dominated) paretoIndices.Add(a.Index);
        }

        // Robustness: count Manhattan-distance-1 grid neighbors that achieve the exact same (Fn, Fp, Failed).
        int RobustNeighbors(int idx)
        {
            var cur = rawCandidates[idx];
            int count = 0;
            for (int j = 0; j < rawCandidates.Count; j++)
            {
                if (j == idx) continue;
                var other = rawCandidates[j];
                int dist = 0;
                for (int d = 0; d < cur.Coords.Length; d++)
                    dist += Math.Abs(cur.Coords[d] - other.Coords[d]);
                if (dist == 1 &&
                    other.Batch.ConfusionMatrix.Fn == cur.Batch.ConfusionMatrix.Fn &&
                    other.Batch.ConfusionMatrix.Fp == cur.Batch.ConfusionMatrix.Fp &&
                    other.Batch.Failed == cur.Batch.Failed)
                    count++;
            }
            return count;
        }

        var candidates = ordered.Select(c => new SweepCandidate(
            c.Index,
            rankByIndex[c.Index],
            paretoIndices.Contains(c.Index),
            RobustNeighbors(c.Index),
            c.Batch.Id,
            c.Params,
            c.Batch.ConfusionMatrix,
            c.Batch.AvgMs,
            c.Batch.MaxMs,
            c.Batch.Completed,
            c.Batch.Failed)).ToArray();

        // Among tied best (same Fn, Fp, Failed), prefer higher RobustNeighbors so AI picks the flat plateau!
        var best = candidates
            .OrderBy(c => c.ConfusionMatrix.Fn)
            .ThenBy(c => c.ConfusionMatrix.Fp)
            .ThenBy(c => c.Failed)
            .ThenByDescending(c => c.RobustNeighbors)
            .ThenBy(c => c.AvgMs)
            .FirstOrDefault();

        var pareto = candidates.Where(c => c.IsPareto).ToArray();
        string sweepId = Contract.Id();
        var sweep = new ParameterSweepResult(sweepId, session, scriptVersionId, metricOutput, ngThreshold,
            NormalizeDirection(ngDirection), candidates.Length, items.Length, best, pareto, candidates, DateTimeOffset.UtcNow);
        store.Put(session, "sweep", sweepId, sweep);
        return sweep;
    }

    async Task<Run> WaitForRun(string session, string runId, int waitSeconds, CancellationToken cancellation)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(10, waitSeconds));
        while (true)
        {
            var run = projects.GetRun(session, runId);
            if (run.Result.State is not ("running" or "queued"))
                return run;
            if (DateTimeOffset.UtcNow >= deadline)
                return run;
            await Task.Delay(80, cancellation);
        }
    }

    static double? ExtractMetric(object? rawData, string metricOutput)
    {
        if (rawData is null) return null;
        var data = rawData is JsonElement existing ? existing : JsonSerializer.SerializeToElement(rawData, Contract.Json);
        if (data.ValueKind != JsonValueKind.Object) return null;

        // 1. Direct tuple/series output (case-insensitive match).
        foreach (var prop in data.EnumerateObject())
        {
            if (!prop.Name.Equals(metricOutput, StringComparison.OrdinalIgnoreCase)) continue;
            if (prop.Value.ValueKind == JsonValueKind.Number) return prop.Value.GetDouble();
            if (prop.Value.ValueKind == JsonValueKind.Array)
            {
                int len = prop.Value.GetArrayLength();
                if (len == 0) return 0;
                if (prop.Value[0].ValueKind == JsonValueKind.Number) return prop.Value[0].GetDouble();
                return len;
            }
        }

        // 2. Iconic region/xld output counted via _objects array.
        if (data.TryGetProperty("_objects", out var objects) && objects.ValueKind == JsonValueKind.Array)
        {
            int count = 0;
            foreach (var obj in objects.EnumerateArray())
            {
                if (obj.TryGetProperty("artifact", out var art) &&
                    art.ValueKind == JsonValueKind.String &&
                    string.Equals(art.GetString(), metricOutput, StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            return count;
        }
        return null;
    }

    static string NormalizeDirection(string? direction) => (direction ?? "gte").Trim().ToLowerInvariant() switch
    {
        "gte" or ">=" => "gte",
        "gt" or ">" => "gt",
        "lte" or "<=" => "lte",
        "lt" or "<" => "lt",
        _ => throw new PluginException("invalid_criteria", "ngDirection must be one of: gte, gt, lte, lt.")
    };

    static string? NormalizeExpected(string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected)) return null;
        return expected.Trim().ToLowerInvariant() switch
        {
            "ok" or "pass" or "good" or "normal" => "ok",
            "ng" or "fail" or "defect" or "bad" => "ng",
            _ => throw new PluginException("invalid_batch", $"Expected label '{expected}' must be 'ok' or 'ng' (or omitted).")
        };
    }

    static bool EvaluateNg(double value, double threshold, string direction) => direction switch
    {
        "gte" => value >= threshold,
        "gt" => value > threshold,
        "lte" => value <= threshold,
        "lt" => value < threshold,
        _ => value >= threshold
    };

    static ConfusionMatrix BuildConfusionMatrix(BatchItemOutcome[] outcomes)
    {
        int tp = outcomes.Count(o => o.Outcome == "tp");
        int tn = outcomes.Count(o => o.Outcome == "tn");
        int fp = outcomes.Count(o => o.Outcome == "fp");
        int fn = outcomes.Count(o => o.Outcome == "fn");
        int unlabeled = outcomes.Count(o => o.Outcome == "unlabeled");
        int errors = outcomes.Count(o => o.Outcome == "error");
        int labeled = tp + tn + fp + fn;

        double? accuracy = labeled > 0 ? Math.Round((double)(tp + tn) / labeled, 4) : null;
        double? precision = (tp + fp) > 0 ? Math.Round((double)tp / (tp + fp), 4) : null;
        double? recall = (tp + fn) > 0 ? Math.Round((double)tp / (tp + fn), 4) : null;
        double? f1 = precision is not null && recall is not null && (precision.Value + recall.Value) > 0
            ? Math.Round(2 * precision.Value * recall.Value / (precision.Value + recall.Value), 4) : null;
        double? overkill = (fp + tn) > 0 ? Math.Round((double)fp / (fp + tn), 4) : null;
        double? escape = (fn + tp) > 0 ? Math.Round((double)fn / (fn + tp), 4) : null;

        return new ConfusionMatrix(tp, tn, fp, fn, unlabeled, errors, accuracy, precision, recall, f1, overkill, escape);
    }

    static List<(int[] Coords, JsonElement Overrides)> ExpandGrid(ParameterSweepAxis[] axes, int cap)
    {
        long total = 1;
        foreach (var axis in axes)
        {
            total *= axis.Values.Length;
            if (total > cap)
                throw new PluginException("sweep_too_large", $"Parameter grid has more than {cap} combinations. Narrow the axes or raise maxCombinations (max {MaxSweepCombinations}).");
        }
        var results = new List<(int[], JsonElement)>((int)total);
        var currentCoords = new int[axes.Length];
        void Recurse(int depth)
        {
            if (depth == axes.Length)
            {
                var obj = new JsonObject();
                for (int i = 0; i < axes.Length; i++)
                    obj[axes[i].Name] = JsonNode.Parse(axes[i].Values[currentCoords[i]].GetRawText());
                results.Add(([.. currentCoords], JsonSerializer.SerializeToElement(obj)));
                return;
            }
            for (int v = 0; v < axes[depth].Values.Length; v++)
            {
                currentCoords[depth] = v;
                Recurse(depth + 1);
            }
        }
        Recurse(0);
        return results;
    }
}
