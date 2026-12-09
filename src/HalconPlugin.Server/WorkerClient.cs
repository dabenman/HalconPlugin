using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace HalconPlugin;

public sealed class WorkerClient(Store store)
{
    static readonly string Worker = Path.GetFullPath(Environment.GetEnvironmentVariable("HALCON_PLUGIN_WORKER") ??
        Path.Combine(AppContext.BaseDirectory, "worker", "HalconPlugin.Worker.exe"));

    public async Task<JobResult> Execute(Job job, string folder, CancellationToken cancellation = default)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(job.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellation);
        string pipeName = "HalconPlugin-" + Contract.Id();
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var process = new Process { StartInfo = new(Worker)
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

    public static string Runner => Worker;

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
                var result = await Execute(new(Contract.Version, Contract.Id(), "probe", engine, script, TimeoutSeconds: 20), dir);
                engines.Add(new { engine, variant = "standard", available = result.State == "completed", result });
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        bool xlNative = false;
        string? installError = null;
        try { xlNative = File.Exists(Path.Combine(new HalconInstallation().NativeDirectory, "halconxl.dll")); }
        catch (PluginException error) { installError = error.Message; }

        return new
        {
            runtime_release = HalconInstallation.Release, engines, install_error = installError,
            workflow = new { tool = "halcon_read_knowledge", id = "halcon-development" },
            xl = new { native_present = xlNative, execution = "unsupported_by_this_package" },
            operating_system = System.Environment.OSVersion.ToString(),
            dotnet = System.Environment.Version.ToString()
        };
    }
}
