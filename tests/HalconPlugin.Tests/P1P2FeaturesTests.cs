using System.IO.Compression;
using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task ProfilerImportAndStepInspectionWorkEndToEnd()
    {
        var client = Open("v3-p1-prof-import");
        string tempImg = Path.Combine(Path.GetTempPath(), $"halcon-p1-img-{Guid.NewGuid():N}.png");
        string tempHdev = Path.Combine(Path.GetTempPath(), $"halcon-p1-src-{Guid.NewGuid():N}.hdev");
        try
        {
            WriteTestPng(tempImg, 160, 160, (r, c) =>
                (r >= 50 && r < 90 && c >= 50 && c < 90) ? (byte)235 : (byte)25);

            const string existingHdev = """
<?xml version="1.0" encoding="UTF-8"?>
<hdevelop file_version="1.2" halcon_version="26.11.1.0">
  <procedure name="main">
    <interface />
    <body>
      <l>read_tuple ('image.tup', ImageFile)</l>
      <l>read_image (Image, ImageFile)</l>
      <l>threshold (Image, Bright, 180, 255)</l>
      <l>connection (Bright, Connected)</l>
      <l>select_shape (Connected, Selected, 'area', 'and', 100, 999999)</l>
      <l>count_obj (Selected, Count)</l>
      <l>write_object (Selected, 'selected.hobj')</l>
      <l>write_tuple (Count, 'count.tup')</l>
    </body>
    <docu id="main"><parameters /></docu>
  </procedure>
</hdevelop>
""";
            File.WriteAllText(tempHdev, existingHdev);

            await client.Start();
            string sid = Get(await client.Tool("halcon_create_session", new { name = "P1 Profiler & Import" }), "id");
            string imageId = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = tempImg, preview = false }), "id");

            // 1. Import existing .hdev
            var imported = await client.Tool("halcon_import_script", new { sessionId = sid, path = tempHdev });
            string versionId = imported.GetProperty("script_version").GetProperty("id").GetString()!;
            Assert.True(imported.GetProperty("line_count").GetInt32() >= 10);

            var inputs = new[] { new { name = "source", kind = "image", id = imageId } };
            var outputs = new[]
            {
                new Output("selected.hobj", "region", OverlayOn: "source"),
                new Output("count.tup", "tuple")
            };

            // 2. Profile script per-statement cycle time
            var profile = await client.Tool("halcon_profile_script", new
            {
                sessionId = sid,
                scriptVersionId = versionId,
                inputs,
                outputs,
                taktBudgetMs = 5000.0
            });
            Assert.True(profile.GetProperty("stages").GetArrayLength() >= 4);
            Assert.True(profile.GetProperty("bottlenecks").GetArrayLength() >= 1);
            Assert.True(profile.GetProperty("meets_takt_budget").GetBoolean());

            // 3. Intermediate step inspection
            var steps = await client.Tool("halcon_inspect_steps", new
            {
                sessionId = sid,
                scriptVersionId = versionId,
                inputs,
                probes = new[]
                {
                    new { variable = "Bright", type = "region", overlayOn = "source" },
                    new { variable = "Selected", type = "region", overlayOn = "source" }
                }
            });
            Assert.Equal("completed", Get(steps, "state"));
            var stepList = steps.GetProperty("steps");
            Assert.Equal(2, stepList.GetArrayLength());
            Assert.Equal(1, stepList[0].GetProperty("object_count").GetInt32());
            Assert.Equal(1, stepList[1].GetProperty("object_count").GetInt32());
            Assert.False(string.IsNullOrEmpty(stepList[0].GetProperty("preview_artifact").GetString()));
        }
        finally
        {
            await client.DisposeAsync();
            try { if (File.Exists(tempImg)) File.Delete(tempImg); } catch { }
            try { if (File.Exists(tempHdev)) File.Delete(tempHdev); } catch { }
        }
    }

    [Fact]
    public async Task LineProfileColormapReportIntegrationAndDlHdictWorkEndToEnd()
    {
        var client = Open("v3-p2-all");
        string tempImg = Path.Combine(Path.GetTempPath(), $"halcon-p2-img-{Guid.NewGuid():N}.png");
        try
        {
            WriteTestPng(tempImg, 128, 128, (r, c) =>
                (c >= 64) ? (byte)240 : (byte)20);

            await client.Start();

            // 1. Verify new UI modes registered (profile, mask, metrology)
            var modes = await client.Tool("halcon_list_ui_modes", new { });
            var modeIds = modes.GetProperty("modes").EnumerateArray().Select(m => m.GetProperty("id").GetString()).ToHashSet();
            Assert.Contains("profile", modeIds);
            Assert.Contains("mask", modeIds);
            Assert.Contains("metrology", modeIds);

            string sid = Get(await client.Tool("halcon_create_session", new { name = "P2 Full Suite" }), "id");
            string imageId = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = tempImg, preview = true }), "id");

            // 2. Line Profile across step edge (col 20 -> col 100 at row 64)
            var lp = await client.Tool("halcon_line_profile", new
            {
                sessionId = sid,
                imageId,
                row1 = 64.0,
                column1 = 20.0,
                row2 = 64.0,
                column2 = 100.0
            });
            Assert.Equal(20.0, lp.GetProperty("min").GetDouble(), 1);
            Assert.Equal(240.0, lp.GetProperty("max").GetDouble(), 1);
            Assert.Equal(220.0, lp.GetProperty("contrast").GetDouble(), 1);
            Assert.True(lp.GetProperty("snr").GetDouble() > 1.0);

            // 3. 3D Height Map Colormap (Turbo & Jet)
            var cmap = await client.Tool("halcon_render_colormap", new { sessionId = sid, imageId, map = "turbo" });
            Assert.Equal("turbo", Get(cmap, "map"));
            Assert.Equal(20.0, cmap.GetProperty("actual_min_z").GetDouble(), 1);
            Assert.Equal(240.0, cmap.GetProperty("actual_max_z").GetDouble(), 1);

            // 4. Run a simple script, then generate HTML+MD report and C#/.hdvp integration ZIP
            const string body = """
read_tuple ('image.tup', ImageFile)
read_image (Image, ImageFile)
threshold (Image, Bright, 128, 255)
count_obj (Bright, Count)
write_object (Bright, 'bright.hobj')
write_tuple (Count, 'count.tup')
""";
            var saved = await client.Tool("halcon_save_script", new
            {
                sessionId = sid,
                engine = "hdev",
                name = "p2_demo.hdev",
                script = body,
                sourceFormat = "body",
                userFormatStatement = "Use HDevelop",
                defaultParameters = new { min_gray = 128 }
            });
            string versionId = Get(saved, "id");
            var runStart = await client.Tool("halcon_run_script", new
            {
                sessionId = sid,
                scriptVersionId = versionId,
                inputs = new[] { new { name = "source", kind = "image", id = imageId } },
                outputs = new[] { new Output("bright.hobj", "region", OverlayOn: "source"), new Output("count.tup", "tuple") }
            });
            var run = await client.WaitForRun(sid, Get(runStart, "id"));
            Assert.Equal("completed", run.Result.State);

            // 4a. Acceptance Report (HTML + Markdown)
            var report = await client.Tool("halcon_generate_report", new { sessionId = sid, runId = run.Id, format = "both" });
            var repFiles = report.GetProperty("files");
            Assert.Equal(2, repFiles.GetArrayLength());
            foreach (var f in repFiles.EnumerateArray())
                Assert.True(File.Exists(f.GetProperty("path").GetString()!));

            // 4b. Production C# Integration + .hdvp Export
            var integ = await client.Tool("halcon_export_integration", new
            {
                sessionId = sid,
                runId = run.Id,
                procedureName = "inspect_bright",
                exportHdvp = true
            });
            string hdvpPath = integ.GetProperty("hdvp_file").GetString()!;
            string zipPath = integ.GetProperty("zip_file").GetProperty("path").GetString()!;
            Assert.True(File.Exists(hdvpPath));
            Assert.True(File.Exists(zipPath));
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                Assert.Contains(zip.Entries, e => e.FullName.EndsWith("HalconIntegrationDemo.csproj"));
                Assert.Contains(zip.Entries, e => e.FullName.EndsWith("Program.cs"));
                Assert.Contains(zip.Entries, e => e.FullName.EndsWith("inspect_bright.hdvp"));
            }

            // 5. Export Native HALCON DL .hdict dataset
            var dl = await client.Tool("halcon_export_dl_dataset", new
            {
                sessionId = sid,
                taskType = "anomaly_detection",
                imageIds = new[] { imageId },
                outputName = "wafer_dl.hdict"
            });
            string hdictPath = dl.GetProperty("hdict_file").GetProperty("path").GetString()!;
            string dlZip = dl.GetProperty("zip_file").GetProperty("path").GetString()!;
            Assert.True(File.Exists(hdictPath));
            Assert.True(new FileInfo(hdictPath).Length > 50);
            Assert.True(File.Exists(dlZip));
        }
        finally
        {
            await client.DisposeAsync();
            try { if (File.Exists(tempImg)) File.Delete(tempImg); } catch { }
        }
    }
}
