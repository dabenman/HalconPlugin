using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace HalconPlugin;

public sealed class DeliveryExtensions(Store store, Projects projects, TaskWorkspace tasks, WorkerClient workers)
{
    public object GenerateReport(string session, string? runId = null, string? batchId = null,
        string? title = null, string format = "html")
    {
        var sess = projects.Require(session);
        Run? run = !string.IsNullOrWhiteSpace(runId) ? projects.GetRun(session, runId) : null;
        BatchEvaluationResult? batch = !string.IsNullOrWhiteSpace(batchId)
            ? store.Get<BatchEvaluationResult>(session, "batch", batchId)
              ?? throw new PluginException("not_found", "Batch evaluation not found.")
            : null;
        if (run is null && batch is null)
        {
            var latestRun = store.List<Run>(session, "run").LastOrDefault();
            if (latestRun is not null) run = latestRun;
        }

        string reportTitle = string.IsNullOrWhiteSpace(title) ? $"HALCON Inspection Acceptance Report — {sess.Name}" : title.Trim();
        string reportId = Contract.Id();
        string outDir = Path.Combine(store.Workspace(session), "deliveries", "report-" + reportId);
        Directory.CreateDirectory(outDir);

        string normFmt = (format ?? "html").Trim().ToLowerInvariant();
        if (normFmt is not ("html" or "markdown" or "md" or "both"))
            throw new PluginException("invalid_format", "Choose format: html, markdown, or both.");

        var files = new List<DeliveryFile>();

        if (normFmt is "markdown" or "md" or "both")
        {
            string md = BuildMarkdownReport(reportTitle, sess, run, batch);
            string mdPath = Path.Combine(outDir, "acceptance-report.md");
            File.WriteAllText(mdPath, md, new UTF8Encoding(false));
            files.Add(new("acceptance-report.md", mdPath, "text/markdown", new FileInfo(mdPath).Length, Contract.Hash(mdPath)));
        }

        if (normFmt is "html" or "both")
        {
            string html = BuildHtmlReport(session, reportTitle, sess, run, batch);
            string htmlPath = Path.Combine(outDir, "acceptance-report.html");
            File.WriteAllText(htmlPath, html, new UTF8Encoding(false));
            files.Add(new("acceptance-report.html", htmlPath, "text/html", new FileInfo(htmlPath).Length, Contract.Hash(htmlPath)));
        }

        return new
        {
            id = reportId,
            session_id = session,
            title = reportTitle,
            run_id = run?.Id,
            batch_id = batch?.Id,
            directory = outDir,
            files
        };
    }

    public object ExportIntegration(string session, string runId, string procedureName = "inspect_frame",
        bool exportHdvp = true)
    {
        projects.Require(session);
        var run = projects.GetRun(session, runId);
        if (run.Input.Kind != "script" || string.IsNullOrWhiteSpace(run.Input.ScriptVersionId))
            throw new PluginException("invalid_run", "Integration export requires a run created from a saved script.");

        var delivery = tasks.Deliver(session, null, runId, reuse: true);
        string scriptFile = delivery.Files[0].Name;
        string scriptPath = delivery.Files[0].Path;
        string engine = run.Input.Engine;
        bool isXl = string.Equals(run.Input.Variant, "xl", StringComparison.OrdinalIgnoreCase);

        string exportId = Contract.Id();
        string outDir = Path.Combine(store.Workspace(session), "deliveries", "integration-" + exportId);
        string srcDir = Path.Combine(outDir, "HalconIntegrationDemo");
        string assetsDir = Path.Combine(srcDir, "assets");
        Directory.CreateDirectory(assetsDir);

        // Copy all portable delivery files (script, inputs, parameters.json, bindings, etc.) except the outer zip.
        foreach (var f in delivery.Files)
        {
            if (f.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(f.Path, Path.Combine(assetsDir, f.Name), overwrite: true);
        }

        string? hdvpPath = null;
        if (exportHdvp && engine == "hdev")
        {
            string safeProc = new string(procedureName.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            if (string.IsNullOrWhiteSpace(safeProc)) safeProc = "inspect_frame";
            hdvpPath = Path.Combine(assetsDir, safeProc + ".hdvp");
            File.WriteAllText(hdvpPath, WrapAsHdvp(File.ReadAllText(scriptPath), safeProc), new UTF8Encoding(false));
        }

        // Generate C# .NET 10 console integration project
        string pkgName = isXl ? "MVTec.HalconDotNetXL" : "MVTec.HalconDotNet";
        string extraPkg = engine == "hscript" && !isXl
            ? "\n    <PackageReference Include=\"MVTec.HScriptEngineDotNet\" Version=\"26111.0.0\" />"
            : "";
        string csproj = $"""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="{pkgName}" Version="26111.0.0" />{extraPkg}
  </ItemGroup>
</Project>
""";
        File.WriteAllText(Path.Combine(srcDir, "HalconIntegrationDemo.csproj"), csproj, new UTF8Encoding(false));

        string programCs = engine == "hscript"
            ? $$"""
using HScriptEngineDotNet;

string assetsDir = Path.GetFullPath(args.Length > 0 ? args[0] : "assets");
Directory.SetCurrentDirectory(assetsDir);

using var engine = new HScriptEngine();
engine.ExecuteProgram("{{scriptFile}}");
Console.WriteLine("HALCON HScript execution completed. Check output tuples/objects in: " + assetsDir);
"""
            : $$"""
using HalconDotNet;

string assetsDir = Path.GetFullPath(args.Length > 0 ? args[0] : "assets");
Directory.SetCurrentDirectory(assetsDir);

using var engine = new HDevEngine();
engine.SetProcedurePath(assetsDir);
using var program = new HDevProgram("{{scriptFile}}");
using var call = new HDevProgramCall(program);
call.Execute();
Console.WriteLine("HALCON HDevelop execution completed. Check output tuples/objects in: " + assetsDir);
""";
        File.WriteAllText(Path.Combine(srcDir, "Program.cs"), programCs, new UTF8Encoding(false));

        string readme = $"""
# HALCON Production Integration Package

- **Engine**: `{engine}` ({(isXl ? "HALCON XL" : "HALCON Standard")} 26.11.1)
- **Entry Script**: `assets/{scriptFile}`
{(hdvpPath is not null ? $"- **Procedure Module**: `assets/{Path.GetFileName(hdvpPath)}`\n" : "")}- **Tunable Parameters**: `assets/parameters.json` (edit without touching script source)

## Quick Start (Windows x64 with HALCON 26.11.1 installed)

```powershell
cd HalconIntegrationDemo
dotnet run -- assets
```
""";
        File.WriteAllText(Path.Combine(srcDir, "README.md"), readme, new UTF8Encoding(false));

        string zipPath = Path.Combine(outDir, "halcon-csharp-integration.zip");
        ZipFile.CreateFromDirectory(srcDir, zipPath, CompressionLevel.Optimal, includeBaseDirectory: true);

        return new
        {
            id = exportId,
            session_id = session,
            run_id = runId,
            engine,
            variant = run.Input.Variant,
            hdvp_file = hdvpPath,
            project_directory = srcDir,
            zip_file = new DeliveryFile("halcon-csharp-integration.zip", zipPath, "application/zip",
                new FileInfo(zipPath).Length, Contract.Hash(zipPath))
        };
    }

    public async Task<object> ExportDlDataset(string session, string taskType = "object_detection",
        string? interactionId = null, string[]? imageIds = null, string outputName = "dl_dataset.hdict",
        CancellationToken cancellation = default)
    {
        projects.Require(session);
        string normTask = (taskType ?? "object_detection").Trim().ToLowerInvariant();
        if (normTask is not ("object_detection" or "anomaly_detection" or "segmentation"))
            throw new PluginException("invalid_dl_task", "Supported taskType: object_detection, anomaly_detection, segmentation.");

        string exportId = Contract.Id();
        string outDir = Path.Combine(store.Workspace(session), "deliveries", "dl-" + exportId);
        string imgDir = Path.Combine(outDir, "images");
        Directory.CreateDirectory(imgDir);

        Interaction? interaction = !string.IsNullOrWhiteSpace(interactionId)
            ? tasks.Interaction(session, interactionId)
            : store.List<Interaction>(session, "interaction").LastOrDefault(i => i.State == "completed");

        var allImages = store.List<ImageInfo>(session, "image");
        var targetImages = imageIds is { Length: > 0 }
            ? allImages.Where(i => imageIds.Contains(i.Id)).ToArray()
            : interaction is not null
                ? allImages.Where(i => interaction.ImageIds.Contains(i.Id)).ToArray()
                : allImages;
        if (targetImages.Length == 0)
            throw new PluginException("no_images", "Import at least one image before exporting a HALCON DL dataset.");

        var allRois = store.List<Roi>(session, "roi").Where(r => !r.Deleted && r.Confirmed).ToArray();
        var samples = new List<DlSampleSpec>();
        int nextImgId = 1;

        foreach (var img in targetImages)
        {
            string srcPath = Path.Combine(store.ImageDirectory(session, img.Id), "input" + Path.GetExtension(img.Name));
            string fileName = $"{nextImgId:D4}_{Contract.Leaf(img.Name)}";
            File.Copy(srcPath, Path.Combine(imgDir, fileName), overwrite: true);

            var bboxes = new List<DlBboxSample>();
            // Include confirmed boxes from review_feedback (excluding false positives) + missed boxes
            if (interaction?.ReviewFeedback is { } fb)
            {
                foreach (var box in fb.Confirmed.Where(b => b.ImageId == img.Id))
                    bboxes.Add(new(box.Top, box.Left, box.Bottom, box.Right, 1));
                foreach (var mRef in fb.Missed)
                {
                    var roi = allRois.FirstOrDefault(r => r.Id == mRef.Id && r.ImageId == img.Id);
                    if (roi is not null) bboxes.Add(RoiToBbox(roi, 1));
                }
            }
            else
            {
                foreach (var roi in allRois.Where(r => r.ImageId == img.Id))
                    bboxes.Add(RoiToBbox(roi, 1));
            }

            string? anomalyLabel = normTask == "anomaly_detection"
                ? (bboxes.Count > 0 ? "nok" : "ok")
                : null;

            samples.Add(new DlSampleSpec(nextImgId++, fileName, anomalyLabel, null,
                normTask == "object_detection" ? bboxes.ToArray() : null));
        }

        string safeOut = Contract.Leaf(outputName);
        if (!safeOut.EndsWith(".hdict", StringComparison.OrdinalIgnoreCase)) safeOut += ".hdict";
        int[] classIds = normTask == "anomaly_detection" ? [] : [1];
        string[] classNames = normTask == "anomaly_detection" ? [] : ["defect"];

        var spec = new DlExportSpec(normTask, safeOut, "images", classIds, classNames, samples.ToArray());
        var job = new Job(Contract.Version, Contract.Id(), "export_dl_hdict", TimeoutSeconds: 60, Variant: "standard", DlExport: spec);
        var result = await workers.Execute(job, outDir, cancellation);
        if (result.State != "completed")
            throw new PluginException(result.Code ?? "dl_export_failed", result.Message ?? "Failed to write HALCON .hdict dataset.");

        string hdictPath = Path.Combine(outDir, safeOut);
        string zipPath = Path.Combine(outDir, "halcon-dl-dataset.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(hdictPath, safeOut);
            foreach (var f in Directory.GetFiles(imgDir))
                zip.CreateEntryFromFile(f, "images/" + Path.GetFileName(f));
        }

        return new
        {
            id = exportId,
            task_type = normTask,
            sample_count = samples.Count,
            hdict_file = new DeliveryFile(safeOut, hdictPath, "application/octet-stream",
                new FileInfo(hdictPath).Length, Contract.Hash(hdictPath)),
            zip_file = new DeliveryFile("halcon-dl-dataset.zip", zipPath, "application/zip",
                new FileInfo(zipPath).Length, Contract.Hash(zipPath))
        };
    }

    static DlBboxSample RoiToBbox(Roi roi, int labelId)
    {
        var g = roi.Geometry;
        if (g.Points is { Length: > 0 })
        {
            double r1 = g.Points.Min(p => p.Row), r2 = g.Points.Max(p => p.Row);
            double c1 = g.Points.Min(p => p.Column), c2 = g.Points.Max(p => p.Column);
            return new(r1, c1, Math.Max(r1 + 1, r2), Math.Max(c1 + 1, c2), labelId);
        }
        return new(g.Row - g.HalfHeight, g.Column - g.HalfWidth, g.Row + g.HalfHeight, g.Column + g.HalfWidth, labelId);
    }

    static string WrapAsHdvp(string hdevSource, string procedureName)
    {
        var doc = XDocument.Parse(hdevSource);
        var main = doc.Root?.Elements("procedure").FirstOrDefault(p => (string?)p.Attribute("name") == "main");
        if (main is null) return hdevSource;
        var proc = new XElement(main);
        proc.SetAttributeValue("name", procedureName);
        var docu = proc.Element("docu");
        if (docu is not null) docu.SetAttributeValue("id", procedureName);
        var hdvp = new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement("hdevelop",
                new XAttribute("file_version", "1.2"),
                new XAttribute("halcon_version", "26.11.1.0"),
                proc));
        return hdvp.ToString();
    }

    static string BuildMarkdownReport(string title, Session sess, Run? run, BatchEvaluationResult? batch)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {title}");
        sb.AppendLine();
        sb.AppendLine($"- **Session**: `{sess.Name}` (`{sess.Id}`)");
        sb.AppendLine($"- **Generated (UTC)**: `{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}Z`");
        if (run is not null)
        {
            sb.AppendLine($"- **Run ID**: `{run.Id}` | **Engine**: `{run.Input.Engine}` ({run.Input.Variant}) | **State**: `{run.Result.State}`");
            sb.AppendLine();
            sb.AppendLine("## Parameters (`parameters.json`)");
            sb.AppendLine("```json");
            sb.AppendLine(JsonSerializer.Serialize(run.Input.Parameters ?? JsonSerializer.SerializeToElement(new { }), Contract.PrettyJson));
            sb.AppendLine("```");
        }
        if (batch is not null)
        {
            var cm = batch.ConfusionMatrix;
            sb.AppendLine();
            sb.AppendLine("## Batch OK/NG Evaluation Summary");
            sb.AppendLine($"- **Total**: {batch.Total} | **Completed**: {batch.Completed} | **Failed**: {batch.Failed}");
            sb.AppendLine($"- **Latency**: Avg `{batch.AvgMs} ms` | P95 `{batch.P95Ms} ms` | Max `{batch.MaxMs} ms`");
            sb.AppendLine();
            sb.AppendLine("| Metric | Value |");
            sb.AppendLine("| --- | --- |");
            sb.AppendLine($"| TP / TN / FP / FN | {cm.Tp} / {cm.Tn} / {cm.Fp} / {cm.Fn} |");
            sb.AppendLine($"| Accuracy | {(cm.Accuracy is { } a ? $"{a:P1}" : "N/A")} |");
            sb.AppendLine($"| Recall | {(cm.Recall is { } r ? $"{r:P1}" : "N/A")} |");
            sb.AppendLine($"| Overkill Rate (FP) | {(cm.OverkillRate is { } o ? $"{o:P1}" : "N/A")} |");
            sb.AppendLine($"| Escape Rate (FN) | {(cm.EscapeRate is { } e ? $"{e:P1}" : "N/A")} |");
        }
        return sb.ToString();
    }

    string BuildHtmlReport(string session, string title, Session sess, Run? run, BatchEvaluationResult? batch)
    {
        static string Esc(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + Esc(title) + "</title>");
        sb.AppendLine("<style>body{font-family:system-ui,-apple-system,sans-serif;max-width:1040px;margin:28px auto;padding:0 20px;color:#0f172a;background:#f8fafc}h1{font-size:22px;margin-bottom:4px}.card{background:#fff;border:1px solid #e2e8f0;border-radius:10px;padding:16px 20px;margin:16px 0}table{width:100%;border-collapse:collapse;font-size:13px}th,td{border:1px solid #e2e8f0;padding:8px 10px;text-align:left}th{background:#f1f5f9}pre{background:#0f172a;color:#e2e8f0;padding:12px;border-radius:8px;overflow:auto;font-size:12px}.gallery{display:grid;grid-template-columns:repeat(auto-fit,minmax(320px,1fr));gap:12px}.gallery img{width:100%;border-radius:6px;border:1px solid #cbd5e1}</style></head><body>");
        sb.AppendLine($"<h1>{Esc(title)}</h1><p style=\"color:#475569\">Session: {Esc(sess.Name)} · Generated {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}Z</p>");

        if (run is not null)
        {
            sb.AppendLine($"<div class=\"card\"><h2>Run Summary</h2><p><b>Run ID:</b> {Esc(run.Id)} · <b>Engine:</b> {Esc(run.Input.Engine)} ({Esc(run.Input.Variant)}) · <b>State:</b> {Esc(run.Result.State)}</p>");
            sb.AppendLine("<h3>Parameters</h3><pre>" + Esc(JsonSerializer.Serialize(run.Input.Parameters ?? JsonSerializer.SerializeToElement(new { }), Contract.PrettyJson)) + "</pre>");
            var previews = (run.Result.Artifacts ?? []).Where(a => a.Kind == "preview").ToArray();
            if (previews.Length > 0)
            {
                sb.AppendLine("<h3>Visual Overlays</h3><div class=\"gallery\">");
                foreach (var art in previews)
                {
                    try
                    {
                        var (_, path) = projects.GetArtifact(session, run.Id, art.Name);
                        string b64 = Convert.ToBase64String(File.ReadAllBytes(path));
                        sb.AppendLine($"<figure style=\"margin:0\"><img src=\"data:image/png;base64,{b64}\" alt=\"{Esc(art.Name)}\"><figcaption style=\"font-size:12px;color:#64748b\">{Esc(art.Source ?? art.Name)}</figcaption></figure>");
                    }
                    catch { }
                }
                sb.AppendLine("</div>");
            }
            sb.AppendLine("</div>");
        }

        if (batch is not null)
        {
            var cm = batch.ConfusionMatrix;
            sb.AppendLine("<div class=\"card\"><h2>Batch OK/NG Confusion Matrix</h2>");
            sb.AppendLine($"<p><b>Total:</b> {batch.Total} · <b>Completed:</b> {batch.Completed} · <b>Latency:</b> Avg {batch.AvgMs} ms / P95 {batch.P95Ms} ms / Max {batch.MaxMs} ms</p>");
            sb.AppendLine($"<table><tr><th>TP</th><th>TN</th><th>FP (Overkill)</th><th>FN (Escape)</th><th>Accuracy</th><th>Recall</th><th>Overkill Rate</th><th>Escape Rate</th></tr>");
            sb.AppendLine($"<tr><td>{cm.Tp}</td><td>{cm.Tn}</td><td>{cm.Fp}</td><td>{cm.Fn}</td><td>{(cm.Accuracy is { } a ? $"{a:P1}" : "—")}</td><td>{(cm.Recall is { } r ? $"{r:P1}" : "—")}</td><td>{(cm.OverkillRate is { } o ? $"{o:P1}" : "—")}</td><td>{(cm.EscapeRate is { } e ? $"{e:P1}" : "—")}</td></tr></table>");
            sb.AppendLine("<h3>Per-Image Results</h3><table><tr><th>Image</th><th>Expected</th><th>Predicted</th><th>Outcome</th><th>Metric</th><th>Elapsed (ms)</th></tr>");
            foreach (var item in batch.Items)
                sb.AppendLine($"<tr><td>{Esc(item.ImageName)}</td><td>{Esc(item.Expected ?? "—")}</td><td>{Esc(item.Predicted ?? "—")}</td><td>{Esc(item.Outcome)}</td><td>{item.MetricValue?.ToString("G6") ?? "—"}</td><td>{item.ElapsedMs}</td></tr>");
            sb.AppendLine("</table></div>");
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }
}
