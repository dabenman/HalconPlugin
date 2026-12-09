using System.IO.Compression;
using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Theory]
    [InlineData("hdev")]
    [InlineData("hscript")]
    public async Task ParameterizedScriptSupportsDefaultsOverridesFixedScriptTuningAndFaultTolerantFallback(string engine)
    {
        var client = Open("v3-param-" + engine);
        string zip;
        string scriptFileName = "param_inspect." + engine;
        try
        {
            await client.Start();
            string sid = Get(await client.Tool("halcon_create_session", new { name = "Parameterized " + engine }), "id");
            string imageId = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = Image, preview = false }), "id");

            var template = await client.Tool("halcon_get_template", new { name = "parameterized", engine });
            string source = Get(template, "script");

            var saved = await client.Tool("halcon_save_script", new
            {
                sessionId = sid,
                engine,
                name = scriptFileName,
                script = source,
                userFormatStatement = "Use " + engine,
                defaultParameters = new { threshold_min = 0, threshold_max = 128, min_area = 100.0, polarity = "dark" }
            });
            string versionId = Get(saved, "id");
            string versionSha = Get(saved, "sha256");

            var outputs = new[]
            {
                new Output("detected-regions.hobj", "region", OverlayOn: "source"),
                new Output("count.tup", "tuple"),
                new Output("param-status.tup", "tuple")
            };

            // 1. First run without explicit parameters -> uses defaultParameters written to parameters.json
            var baseStarted = await client.Tool("halcon_run_script", new
            {
                sessionId = sid,
                scriptVersionId = versionId,
                inputs = new[] { new { name = "source", kind = "image", id = imageId } },
                outputs
            });
            var baseRun = await client.WaitForRun(sid, Get(baseStarted, "id"));
            Assert.True(baseRun.Result.State == "completed", baseRun.Result.Message);
            var baseStatus = ((JsonElement)baseRun.Result.Data!).GetProperty("param-status.tup");
            Assert.Equal("external_file", baseStatus[0].GetString());
            Assert.Equal(128, baseStatus[2].GetDouble());
            Assert.Equal(100.0, baseStatus[3].GetDouble());
            Assert.Equal("dark", baseStatus[4].GetString());

            // 2. Fixed-script parameter tuning mode -> same scriptVersionId & sha256, only parameters.json changes
            var tunedStarted = await client.Tool("halcon_tune_parameters", new
            {
                sessionId = sid,
                baseRunId = baseRun.Id,
                parameters = new { threshold_max = 75, min_area = 450.0 },
                requestId = "tune-" + engine + "-1"
            });
            Assert.Equal(versionId, Get(tunedStarted, "fixed_script_version_id"));
            Assert.Equal(versionSha, Get(tunedStarted, "fixed_script_sha256"));
            Assert.Equal(0, tunedStarted.GetProperty("merged_parameters").GetProperty("threshold_min").GetInt32());
            Assert.Equal(75, tunedStarted.GetProperty("merged_parameters").GetProperty("threshold_max").GetInt32());
            Assert.Equal("dark", tunedStarted.GetProperty("merged_parameters").GetProperty("polarity").GetString());

            // Idempotent retry on halcon_tune_parameters returns same run ID
            var tunedRetry = await client.Tool("halcon_tune_parameters", new
            {
                sessionId = sid,
                baseRunId = baseRun.Id,
                parameters = new { threshold_max = 75, min_area = 450.0 },
                requestId = "tune-" + engine + "-1"
            });
            Assert.Equal(Get(tunedStarted, "id"), Get(tunedRetry, "id"));

            var tunedRun = await client.WaitForRun(sid, Get(tunedStarted, "id"));
            Assert.True(tunedRun.Result.State == "completed", tunedRun.Result.Message);
            Assert.Equal(versionId, tunedRun.Input.ScriptVersionId);
            Assert.Equal(versionSha, tunedRun.Input.ScriptSha256);

            var tunedStatus = ((JsonElement)tunedRun.Result.Data!).GetProperty("param-status.tup");
            Assert.Equal("external_file", tunedStatus[0].GetString());
            Assert.Equal(0, tunedStatus[1].GetDouble());
            Assert.Equal(75, tunedStatus[2].GetDouble());
            Assert.Equal(450.0, tunedStatus[3].GetDouble());
            Assert.Equal("dark", tunedStatus[4].GetString());

            // 3. Present result exposes parameters_file alongside script_and_zip
            var presented = await client.Call("halcon_present_result", new { sessionId = sid, runId = tunedRun.Id });
            var summary = presented.GetProperty("structuredContent");
            Assert.Equal("ready", Get(summary, "delivery_state"));
            Assert.Equal(versionId, Get(summary, "script_version_id"));
            string paramPath = Get(summary.GetProperty("parameters_file"), "path");
            Assert.True(File.Exists(paramPath));
            string paramText = await File.ReadAllTextAsync(paramPath);
            Assert.Contains("\n", paramText);
            Assert.Contains("\"threshold_max\": 75", paramText);
            zip = Get(summary.GetProperty("script_and_zip")[1], "path");
        }
        finally { await client.DisposeAsync(); }

        // 4. Extract portable ZIP and prove standalone native execution for all 4 parameter scenarios
        string moved = Path.Combine(Evidence, "moved-param-" + engine + "-" + Contract.Id());
        ZipFile.ExtractToDirectory(zip, moved);
        string nativeScript = Path.Combine(moved, scriptFileName);
        string paramFile = Path.Combine(moved, "parameters.json");
        string statusFile = Path.Combine(moved, "param-status.tup");

        // Case A: Manually edit parameters.json (without touching script!) -> external overrides apply
        await File.WriteAllTextAsync(paramFile, """{"threshold_min": 5, "threshold_max": 60, "min_area": 800, "polarity": "dark"}""");
        await ExecuteNative(nativeScript);
        var statusA = ParseParamStatus(await File.ReadAllTextAsync(statusFile));
        Assert.Equal("external_file", statusA.Source);
        Assert.Equal(5.0, statusA.ThresholdMin);
        Assert.Equal(60.0, statusA.ThresholdMax);
        Assert.Equal(800.0, statusA.MinArea);
        Assert.Equal("dark", statusA.Polarity);

        // Case B: Missing parameters.json -> falls back cleanly to top-of-script defaults
        File.Delete(paramFile);
        await ExecuteNative(nativeScript);
        var statusB = ParseParamStatus(await File.ReadAllTextAsync(statusFile));
        Assert.Equal("default", statusB.Source);
        Assert.Equal(0.0, statusB.ThresholdMin);
        Assert.Equal(128.0, statusB.ThresholdMax);
        Assert.Equal(100.0, statusB.MinArea);
        Assert.Equal("dark", statusB.Polarity);

        // Case C: Corrupted / broken JSON in parameters.json -> does not crash, falls back to defaults
        await File.WriteAllTextAsync(paramFile, "{ broken json !!! not valid");
        await ExecuteNative(nativeScript);
        var statusC = ParseParamStatus(await File.ReadAllTextAsync(statusFile));
        Assert.Equal("fallback_on_error", statusC.Source);
        Assert.Equal(0.0, statusC.ThresholdMin);
        Assert.Equal(128.0, statusC.ThresholdMax);
        Assert.Equal(100.0, statusC.MinArea);
        Assert.Equal("dark", statusC.Polarity);

        // Case D: Wrong type on one key, valid override on another -> bad key keeps default, good key applies
        await File.WriteAllTextAsync(paramFile, """{"threshold_max": "not_a_number", "min_area": 250}""");
        await ExecuteNative(nativeScript);
        var statusD = ParseParamStatus(await File.ReadAllTextAsync(statusFile));
        Assert.Equal("external_file", statusD.Source);
        Assert.Equal(0.0, statusD.ThresholdMin);
        Assert.Equal(128.0, statusD.ThresholdMax);
        Assert.Equal(250.0, statusD.MinArea);
        Assert.Equal("dark", statusD.Polarity);

        Contract.Write(Path.Combine(Evidence, "v3-param-" + engine + ".json"), new
        {
            engine,
            fixedScriptTuning = true,
            manualEdit = true,
            missingFallback = true,
            corruptedFallback = true,
            partialTypeFallback = true
        });
    }

    static (string Source, double ThresholdMin, double ThresholdMax, double MinArea, string Polarity) ParseParamStatus(string tupText)
    {
        var lines = tupText.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // Line 0 = tuple length ("05"), Lines 1..5 = type-prefixed HALCON .tup values:
        // "5 <len> <string>" for strings, "1 <int>" or "2 <double>" for numbers.
        static string Str(string line) => line.Split(' ', 3)[2];
        static double Num(string line) => double.Parse(line.Split(' ', 2)[1], System.Globalization.CultureInfo.InvariantCulture);
        return (Str(lines[1]), Num(lines[2]), Num(lines[3]), Num(lines[4]), Str(lines[5]));
    }
}
