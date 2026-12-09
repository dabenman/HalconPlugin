using System.Text.Json;

namespace HalconPlugin;

public record NumericCheck(string Artifact, int Index = 0, double? Expected = null,
    double? Minimum = null, double? Maximum = null, double Tolerance = 0, bool Count = false);
public record PositionCheck(string Rows, string Columns, string ReferenceAssetId, double TolerancePixels = 2);

public sealed class RunEvaluation(Store store, Projects projects)
{
    public object Evaluate(string session, string runId, NumericCheck[] checks, PositionCheck? positions)
    {
        lock (projects.SyncRoot)
        {
            var run = projects.GetRun(session, runId);
            if (run.Result.State != "completed") throw new PluginException("run_incomplete", "Evaluate a completed run.");
            if (checks.Length == 0 && positions is null)
                throw new PluginException("criteria_required", "Provide explicit acceptance criteria.");
            var data = JsonSerializer.SerializeToElement(run.Result.Data, Contract.Json);
            var outcomes = new List<object>();
            bool passed = true;
            foreach (var check in checks)
            {
                if (!double.IsFinite(check.Tolerance) || check.Tolerance < 0 ||
                    new[] { check.Expected, check.Minimum, check.Maximum }.Any(v => v.HasValue && !double.IsFinite(v.Value)) ||
                    (check.Expected is null && check.Minimum is null && check.Maximum is null) ||
                    (check.Minimum is not null && check.Maximum is not null && check.Minimum > check.Maximum))
                    throw new PluginException("invalid_criteria", "Use finite criteria and a nonnegative tolerance.");
                var tuple = Tuple(data, check.Artifact);
                if (!check.Count && (check.Index < 0 || check.Index >= tuple.GetArrayLength()))
                    throw new PluginException("invalid_criteria", "Tuple index is outside the declared output.");
                double value = check.Count ? tuple.GetArrayLength() : tuple[check.Index].GetDouble();
                bool ok = double.IsFinite(value) && (check.Expected is null || Math.Abs(value - check.Expected.Value) <= check.Tolerance) &&
                    (check.Minimum is null || value >= check.Minimum) && (check.Maximum is null || value <= check.Maximum);
                passed &= ok;
                outcomes.Add(new { criterion = check, value, passed = ok });
            }
            object? spatial = null;
            if (positions is not null)
            {
                if (!double.IsFinite(positions.TolerancePixels) || positions.TolerancePixels <= 0)
                    throw new PluginException("invalid_criteria", "Use a positive finite position tolerance.");
                var asset = store.Get<FileAsset>(session, "asset", Store.Id(positions.ReferenceAssetId)) ??
                    throw new PluginException("not_found", "Reference asset is not in this task.");
                string path = Path.Combine(store.Workspace(session), "assets", asset.Id, Contract.Leaf(asset.File));
                if (Contract.Hash(path) != asset.Sha256) throw new PluginException("input_changed", "Reference data changed.");
                var reference = Contract.Read<JsonElement>(path);
                if (reference.TryGetProperty("image_sha256", out var imageHash) &&
                    !(run.Input.Inputs ?? []).Any(i => i.ImageInfo is not null && i.Sha256 == imageHash.GetString()) &&
                    run.Input.ImageInfo?.Sha256 != imageHash.GetString())
                    throw new PluginException("reference_image_mismatch", "Reference annotations belong to a different image.");
                var expected = reference.GetProperty("expected").Deserialize<Position[]>(Contract.Json)!;
                double[] rows = Tuple(data, positions.Rows).EnumerateArray().Select(v => v.GetDouble()).ToArray();
                double[] columns = Tuple(data, positions.Columns).EnumerateArray().Select(v => v.GetDouble()).ToArray();
                if (rows.Length != columns.Length || rows.Concat(columns).Any(v => !double.IsFinite(v)) ||
                    expected.Any(p => !double.IsFinite(p.Row) || !double.IsFinite(p.Column)))
                    throw new PluginException("invalid_positions", "Coordinates must be finite paired arrays.");
                double limit = positions.TolerancePixels * positions.TolerancePixels;
                double Distance(int i, int j) => Math.Pow(rows[i] - expected[j].Row, 2) + Math.Pow(columns[i] - expected[j].Column, 2);
                int[] owner = Enumerable.Repeat(-1, expected.Length).ToArray();
                bool Assign(int i, bool[] seen)
                {
                    foreach (int j in Enumerable.Range(0, expected.Length).Where(j => Distance(i, j) <= limit).OrderBy(j => Distance(i, j)))
                    {
                        if (seen[j]) continue;
                        seen[j] = true;
                        if (owner[j] < 0 || Assign(owner[j], seen)) { owner[j] = i; return true; }
                    }
                    return false;
                }
                int matched = Enumerable.Range(0, rows.Length).Count(i => Assign(i, new bool[expected.Length]));
                var assigned = owner.Where(i => i >= 0).ToHashSet();
                int duplicates = Enumerable.Range(0, rows.Length).Count(i => !assigned.Contains(i) &&
                    Enumerable.Range(0, expected.Length).Any(j => Distance(i, j) <= limit));
                int falsePositives = rows.Length - matched - duplicates;
                double? maxError = matched == 0 ? null : Enumerable.Range(0, expected.Length).Where(j => owner[j] >= 0)
                    .Max(j => Math.Sqrt(Distance(owner[j], j)));
                bool ok = matched == expected.Length && matched == rows.Length;
                passed &= ok;
                spatial = new { passed = ok, expected = expected.Length, actual = rows.Length, matched,
                    missed = expected.Length - matched, false_positives = falsePositives, duplicates,
                    maximum_error_pixels = maxError, criteria = positions, reference_sha256 = asset.Sha256 };
            }
            string id = Contract.Id();
            var report = new { id, run_id = runId, script_sha256 = run.Input.ScriptSha256,
                verification = passed ? "passed" : "failed", created = DateTimeOffset.UtcNow, checks = outcomes, positions = spatial };
            string name = "evaluation-" + id + ".json";
            string destination = Path.Combine(store.RunDirectory(session, runId), name);
            Contract.Write(destination, report);
            var artifact = new Artifact(name, "evaluation", new FileInfo(destination).Length, Contract.Hash(destination));
            store.Put(session, "run", runId, run with { Result = run.Result with
                { Verification = passed ? "passed" : "failed", Artifacts = (run.Result.Artifacts ?? []).Append(artifact).ToArray() } });
            return report;
        }
    }

    static JsonElement Tuple(JsonElement data, string name)
    {
        if (!data.TryGetProperty(name, out var tuple) || tuple.ValueKind != JsonValueKind.Array)
            throw new PluginException("output_missing", "The criterion must name a declared tuple output.");
        return tuple;
    }
}
