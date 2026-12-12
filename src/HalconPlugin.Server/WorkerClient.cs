using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HalconPlugin;

public sealed class WorkerClient(Store store)
{
    static readonly string Worker = Path.GetFullPath(Environment.GetEnvironmentVariable("HALCON_PLUGIN_WORKER") ??
        Path.Combine(AppContext.BaseDirectory, "worker", "HalconPlugin.Worker.exe"));

    static readonly string WorkerXl = ResolveXlWorker();

    static string ResolveXlWorker()
    {
        if (Environment.GetEnvironmentVariable("HALCON_PLUGIN_WORKER_XL") is { Length: > 0 } explicitPath)
            return Path.GetFullPath(explicitPath);
        string published = Path.Combine(AppContext.BaseDirectory, "worker-xl", "HalconPlugin.WorkerXL.exe");
        if (File.Exists(published)) return Path.GetFullPath(published);
        string? workerParent = Path.GetDirectoryName(Path.GetDirectoryName(Worker));
        if (workerParent is not null)
        {
            string sibling = Path.Combine(workerParent, "worker-xl", "HalconPlugin.WorkerXL.exe");
            if (File.Exists(sibling)) return Path.GetFullPath(sibling);
        }
        if (Worker.Contains("HalconPlugin.Worker", StringComparison.OrdinalIgnoreCase))
        {
            string dev = Worker.Replace("HalconPlugin.Worker", "HalconPlugin.WorkerXL", StringComparison.OrdinalIgnoreCase);
            if (File.Exists(dev)) return Path.GetFullPath(dev);
        }
        return Path.GetFullPath(published);
    }

    public static bool HasXlWorker => !string.IsNullOrWhiteSpace(RemoteXlWorkerUrl) || File.Exists(WorkerXl);
    public static string? RemoteWorkerUrl => Environment.GetEnvironmentVariable("HALCON_REMOTE_WORKER_URL");
    public static string? RemoteXlWorkerUrl => Environment.GetEnvironmentVariable("HALCON_REMOTE_WORKER_XL_URL");
    static readonly HttpClient RemoteHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static int AutoXlThreshold
    {
        get
        {
            string? raw = Environment.GetEnvironmentVariable("HALCON_XL_AUTO_THRESHOLD");
            return int.TryParse(raw, out int value) && value >= 64 ? value : Contract.StandardMaxDimension;
        }
    }

    public static string Runner => Worker;
    public static string RunnerFor(string? variant) => string.Equals(variant, "xl", StringComparison.OrdinalIgnoreCase) ? WorkerXl : Worker;

    public static bool IsXlRequiredError(JobResult result)
    {
        if (result.State == "completed") return false;
        string text = (result.Code ?? "") + " " + (result.Message ?? "");
        return text.Contains("HALCON XL", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("32768", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("too large", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("out of range", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Wrong value of control parameter", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("error #13", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("error #14", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("error #2100", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("error #3010", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("error #3255", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("image size", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<JobResult> Execute(Job job, string folder, CancellationToken cancellation = default)
    {
        bool useXl = string.Equals(job.Variant, "xl", StringComparison.OrdinalIgnoreCase);
        string? remoteUrl = useXl ? RemoteXlWorkerUrl : RemoteWorkerUrl;
        if (!string.IsNullOrWhiteSpace(remoteUrl))
            return await ExecuteRemote(job, folder, remoteUrl, cancellation);
        string executable = useXl ? WorkerXl : Worker;
        if (useXl && !File.Exists(executable))
            return new("failed", "xl_worker_missing", "HALCON XL worker binary (HalconPlugin.WorkerXL.exe) was not found.");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(job.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellation);
        string pipeName = "HalconPlugin-" + Contract.Id();
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var process = new Process { StartInfo = new(executable)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        }};
        process.StartInfo.ArgumentList.Add("pipe");
        process.StartInfo.ArgumentList.Add(pipeName);

        try
        {
            new HalconInstallation().Configure(process.StartInfo.Environment);
            process.Start();
        }
        catch (Exception e)
        {
            return new("failed", e is PluginException plugin ? plugin.Code : "worker_unavailable", e.Message);
        }

        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEndAsync();
        try
        {
            var connected = pipe.WaitForConnectionAsync(linked.Token);
            var exited = process.WaitForExitAsync(CancellationToken.None);
            if (await Task.WhenAny(connected, exited) == exited && !pipe.IsConnected)
                return new("failed", "worker_exited", $"Worker exited ({process.ExitCode}). {await stderr}");
            await connected;
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(job, Contract.Json).AsMemory(), linked.Token);
            string? json = await reader.ReadLineAsync(linked.Token);
            await process.WaitForExitAsync(linked.Token);
            if (json is null)
                return new("failed", "worker_exited", $"Worker exited ({process.ExitCode}). {await stderr}");
            return JsonSerializer.Deserialize<JobResult>(json, Contract.Json) ??
                new("failed", "invalid_worker_response", "Worker response did not contain a result.");
        }
        catch (OperationCanceledException)
        {
            return cancellation.IsCancellationRequested ? new("cancelled", "cancelled", "Run cancelled.") :
                new("timed_out", "timed_out", $"Worker exceeded {job.TimeoutSeconds} seconds.");
        }
        catch (Exception e)
        {
            return new("failed", "worker_error", e.Message);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    async Task<JobResult> ExecuteRemote(Job job, string folder, string baseUrl, CancellationToken cancellation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(job.TimeoutSeconds + 15));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellation);
        string tmp = Path.Combine(Path.GetTempPath(), "halcon-rpc-" + Contract.Id());
        Directory.CreateDirectory(tmp);
        string reqZip = Path.Combine(tmp, "req.zip");
        string respZip = Path.Combine(tmp, "resp.zip");
        try
        {
            string jobFile = Path.Combine(tmp, "remote-job.json");
            Contract.Write(jobFile, job);
            using (var archive = ZipFile.Open(reqZip, ZipArchiveMode.Create))
            {
                archive.CreateEntryFromFile(jobFile, "remote-job.json");
                foreach (var file in Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly))
                    archive.CreateEntryFromFile(file, Path.GetFileName(file));
            }
            string endpoint = baseUrl.TrimEnd('/') + "/execute";
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StreamContent(File.OpenRead(reqZip))
            };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            string? token = Environment.GetEnvironmentVariable("HALCON_REMOTE_WORKER_TOKEN");
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await RemoteHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (!resp.IsSuccessStatusCode)
                return new("failed", "remote_worker_error", $"Remote HALCON worker returned HTTP {(int)resp.StatusCode}.");
            await using (var fs = File.Create(respZip))
                await resp.Content.CopyToAsync(fs, linked.Token);
            ZipFile.ExtractToDirectory(respZip, folder, overwriteFiles: true);
            string resultFile = Path.Combine(folder, "remote-result.json");
            if (!File.Exists(resultFile))
                return new("failed", "invalid_worker_response", "Remote worker response missing remote-result.json.");
            var result = Contract.Read<JobResult>(resultFile);
            try { File.Delete(resultFile); } catch { }
            return result;
        }
        catch (OperationCanceledException)
        {
            return cancellation.IsCancellationRequested
                ? new("cancelled", "cancelled", "Run cancelled.")
                : new("timed_out", "timed_out", $"Remote worker exceeded {job.TimeoutSeconds} seconds.");
        }
        catch (Exception e)
        {
            return new("failed", "remote_worker_error", e.Message);
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }

    public async Task<object> EnvironmentReport()
    {
        List<object> engines = [];
        foreach (string engine in new[] { "hscript", "hdev" })
        {
            string dir = Path.Combine(store.Root, "temp", Contract.Id());
            Directory.CreateDirectory(dir);
            try
            {
                string script = engine == "hscript" ? "probe.hscript" : "probe.hdev";
                File.Copy(Path.Combine(AppContext.BaseDirectory, "templates", script), Path.Combine(dir, script));
                var result = await Execute(new(Contract.Version, Contract.Id(), "probe", engine, script, TimeoutSeconds: 20, Variant: "standard"), dir);
                engines.Add(new { engine, variant = "standard", available = result.State == "completed", result });
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        bool xlNative = false;
        string? installError = null;
        try { xlNative = File.Exists(Path.Combine(new HalconInstallation().NativeDirectory, "halconxl.dll")); }
        catch (PluginException error) { installError = error.Message; }

        bool xlWorker = HasXlWorker;
        bool xlAvailable = false;
        if (xlNative && xlWorker)
        {
            string dir = Path.Combine(store.Root, "temp", Contract.Id());
            Directory.CreateDirectory(dir);
            try
            {
                File.Copy(Path.Combine(AppContext.BaseDirectory, "templates", "probe.hdev"), Path.Combine(dir, "probe.hdev"));
                var xlResult = await Execute(new(Contract.Version, Contract.Id(), "probe", "hdev", "probe.hdev", TimeoutSeconds: 20, Variant: "xl"), dir);
                xlAvailable = xlResult.State == "completed";
                engines.Add(new { engine = "hdev", variant = "xl", available = xlAvailable, result = xlResult });
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        return new
        {
            runtime_release = HalconInstallation.Release, engines, install_error = installError,
            workflow = new { tool = "halcon_read_knowledge", id = "halcon-development" },
            xl = new
            {
                native_present = xlNative,
                worker_present = xlWorker,
                available = xlAvailable,
                execution = xlAvailable ? "hdev_supported" : "unavailable",
                hscript_xl = "unsupported_by_halcon_26_11",
                auto_threshold_px = AutoXlThreshold
            },
            remote_worker = new
            {
                standard_url = RemoteWorkerUrl,
                xl_url = RemoteXlWorkerUrl,
                active = !string.IsNullOrWhiteSpace(RemoteWorkerUrl) || !string.IsNullOrWhiteSpace(RemoteXlWorkerUrl)
            },
            operating_system = System.Environment.OSVersion.ToString(),
            dotnet = System.Environment.Version.ToString()
        };
    }
}
