using System.Diagnostics;
using System.IO.Compression;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HalconDotNet;
#if !HALCON_XL
using HScriptEngineDotNet;
#endif

namespace HalconPlugin;

internal static class Program
{
    static async Task<int> Main(string[] args)
    {
        if (args is ["pipe", var pipeName])
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            await pipe.ConnectAsync(5000);
            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            var job = JsonSerializer.Deserialize<Job>((await reader.ReadLineAsync())!, Contract.Json)!;
            await writer.WriteLineAsync(JsonSerializer.Serialize(Execute(job), Contract.Json));
            return 0;
        }
        if (args is ["replay", var manifest])
        {
            try
            {
                string path = Path.GetFullPath(manifest);
                Directory.SetCurrentDirectory(Path.GetDirectoryName(path)!);
                var job = Contract.Read<Job>(path);
                var result = Execute(job);
                Contract.Write("replay-result.json", result);
                Console.WriteLine(JsonSerializer.Serialize(result, Contract.Json));
                return result.State == "completed" ? 0 : 1;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }
        if (args is ["native", var nativeFile])
        {
            try
            {
                string path = Path.GetFullPath(nativeFile);
                Directory.SetCurrentDirectory(Path.GetDirectoryName(path)!);
                ConfigureRuntime();
                ExecuteScript(Path.GetExtension(path).TrimStart('.'), Path.GetFileName(path));
                Console.WriteLine("Native script executed without preparing plugin snapshot files.");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { try { HOperatorSet.SetSystem("return_license", "true"); } catch { } }
        }
        if (args.Length >= 1 && args[0] == "serve")
            return await ServeRemote(args[1..]);
        Console.Error.WriteLine("Usage: HalconPlugin.Worker replay <project.json> | serve [--listen http://127.0.0.1:5876/] [--token <secret>]");
        return 2;
    }

    static async Task<int> ServeRemote(string[] args)
    {
        string listen = "http://127.0.0.1:5876/";
        string? token = Environment.GetEnvironmentVariable("HALCON_REMOTE_WORKER_TOKEN");
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--listen" && i + 1 < args.Length) listen = args[++i];
            else if (args[i] == "--token" && i + 1 < args.Length) token = args[++i];
        }
        if (!listen.EndsWith('/')) listen += "/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(listen);
        listener.Start();
        Console.WriteLine($"HALCON Remote Worker listening on {listen} (variant: {(IsXlBuild ? "xl" : "standard")})");
        while (listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(async () =>
            {
                try
                {
                    if (!string.IsNullOrEmpty(token))
                    {
                        string auth = ctx.Request.Headers["Authorization"] ?? "";
                        if (!string.Equals(auth, "Bearer " + token, StringComparison.Ordinal))
                        {
                            ctx.Response.StatusCode = 401;
                            ctx.Response.Close();
                            return;
                        }
                    }
                    if (ctx.Request.HttpMethod == "GET" && ctx.Request.Url?.AbsolutePath == "/health")
                    {
                        byte[] ok = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { ok = true, variant = IsXlBuild ? "xl" : "standard" }));
                        ctx.Response.ContentType = "application/json";
                        await ctx.Response.OutputStream.WriteAsync(ok);
                        ctx.Response.Close();
                        return;
                    }
                    if (ctx.Request.HttpMethod != "POST" || ctx.Request.Url?.AbsolutePath != "/execute")
                    {
                        ctx.Response.StatusCode = 404;
                        ctx.Response.Close();
                        return;
                    }
                    string workDir = Path.Combine(Path.GetTempPath(), "halcon-remote-" + Contract.Id());
                    Directory.CreateDirectory(workDir);
                    string reqZip = Path.Combine(workDir, "req.zip");
                    string jobDir = Path.Combine(workDir, "job");
                    string respZip = Path.Combine(workDir, "resp.zip");
                    try
                    {
                        await using (var fs = File.Create(reqZip))
                            await ctx.Request.InputStream.CopyToAsync(fs);
                        ZipFile.ExtractToDirectory(reqZip, jobDir, overwriteFiles: true);
                        var beforeFiles = Directory.GetFiles(jobDir, "*", SearchOption.TopDirectoryOnly)
                            .ToDictionary(f => Path.GetFileName(f)!, f => new FileInfo(f).LastWriteTimeUtc, StringComparer.OrdinalIgnoreCase);
                        var job = Contract.Read<Job>(Path.Combine(jobDir, "remote-job.json"));
                        string prevDir = Directory.GetCurrentDirectory();
                        JobResult result;
                        lock (RemoteExecGate)
                        {
                            Directory.SetCurrentDirectory(jobDir);
                            try { result = Execute(job); }
                            finally { Directory.SetCurrentDirectory(prevDir); }
                        }
                        Contract.Write(Path.Combine(jobDir, "remote-result.json"), result);
                        using (var archive = ZipFile.Open(respZip, ZipArchiveMode.Create))
                        {
                            archive.CreateEntryFromFile(Path.Combine(jobDir, "remote-result.json"), "remote-result.json");
                            foreach (var file in Directory.GetFiles(jobDir, "*", SearchOption.TopDirectoryOnly))
                            {
                                string name = Path.GetFileName(file);
                                if (name is "remote-job.json" or "remote-result.json") continue;
                                if (!beforeFiles.TryGetValue(name, out var prevTime) || new FileInfo(file).LastWriteTimeUtc > prevTime)
                                    archive.CreateEntryFromFile(file, name);
                            }
                        }
                        ctx.Response.ContentType = "application/zip";
                        await using var outStream = File.OpenRead(respZip);
                        await outStream.CopyToAsync(ctx.Response.OutputStream);
                    }
                    finally
                    {
                        ctx.Response.Close();
                        try { Directory.Delete(workDir, recursive: true); } catch { }
                    }
                }
                catch
                {
                    try { ctx.Response.StatusCode = 500; ctx.Response.Close(); } catch { }
                }
            });
        }
        return 0;
    }

    static readonly object RemoteExecGate = new();
#if HALCON_XL
    const bool IsXlBuild = true;
#else
    const bool IsXlBuild = false;
#endif

    static JobResult Execute(Job job)
    {
        try
        {
            ConfigureRuntime();
            return ExecuteInRuntime(job);
        }
        catch (Exception error)
        {
#if !HALCON_XL
            string message = error is HScriptEngineException scriptError ? scriptError.Message + " " + scriptError.GetErrorMessage() : error.Message;
#else
            string message = error.Message;
#endif
            var root = error.GetBaseException();
            if (message != root.Message)
                message += " " + root.Message;
            string code = error is PluginException plugin ? plugin.Code : root switch
            {
                DllNotFoundException or BadImageFormatException or FileNotFoundException => "dependency_missing",
                OutOfMemoryException => "resource_exhausted",
                _ when message.Contains("license", StringComparison.OrdinalIgnoreCase) => "license_error",
                _ when message.Contains("memory", StringComparison.OrdinalIgnoreCase) => "resource_exhausted",
                _ when job.Kind == "inspect" => "decode_failed",
                _ => "execution_failed"
            };
            return new("failed", code, message);
        }
    }

    static void ConfigureRuntime()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PluginException("architecture_unsupported", "HALCON Plugin requires Windows x64.");

        var install = new HalconInstallation();
        var variables = new Dictionary<string, string?>();
        install.Configure(variables);
        foreach (var variable in variables)
            Environment.SetEnvironmentVariable(variable.Key, variable.Value);

        if (!SetDllDirectory(install.NativeDirectory))
            throw new PluginException("runtime_missing", "Could not configure the HALCON native DLL directory.");
#if HALCON_XL
        string nativeDll = Path.Combine(install.NativeDirectory, "halconxl.dll");
        if (!File.Exists(nativeDll))
            throw new PluginException("xl_runtime_missing", "HALCON XL native library (halconxl.dll) was not found in the installed HALCON directory.");
#else
        string nativeDll = Path.Combine(install.NativeDirectory, "halcon.dll");
#endif
        string? native = System.Diagnostics.FileVersionInfo.GetVersionInfo(nativeDll).ProductVersion;
        if (native?.StartsWith("26.11.1", StringComparison.Ordinal) != true)
            throw new PluginException("runtime_version_mismatch", $"Expected HALCON native 26.11.1. Found {native ?? "unknown"}.");
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
        EntryPoint = "SetDllDirectoryW", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool SetDllDirectory(string path);

    static JobResult ExecuteInRuntime(Job job)
    {
        if (job.SchemaVersion is < 1 or > Contract.Version)
            throw new PluginException("schema_version", "Unsupported job schema version.");
        try
        {
            return job.Kind switch
            {
                "inspect" => new("completed", Data: Inspect(job.Image!, createPreview: job.Preview)),
                "crop" => new("completed", Data: CropPatch(job.Image!, job.Crop ?? throw new PluginException("invalid_crop", "Crop specification is required."))),
                "pixel_patch" => new("completed", Data: ReadPixelPatch(job.Image!, job.PixelPatch ?? throw new PluginException("invalid_pixel_patch", "Pixel patch specification is required."))),
                "line_profile" => new("completed", Data: LineProfile(job.Image!, job.LineProfile ?? throw new PluginException("invalid_profile", "Line profile specification is required."))),
                "colormap" => new("completed", Data: RenderColormap(job.Image!, job.Colormap ?? new ColormapSpec())),
                "export_dl_hdict" => new("completed", Data: ExportDlHdict(job.DlExport ?? throw new PluginException("invalid_dl_export", "DL export specification is required."))),
                "probe" => Probe(job),
                "script" => RunScript(job),
                "prepare" => PrepareOnly(job),
                "matching" => Matching(job),
                _ => throw new PluginException("invalid_job", $"Unknown job kind: {job.Kind}.")
            };
        }
        finally
        {
            try { HOperatorSet.SetSystem("return_license", "true"); }
            catch (Exception) { /* Preserve any original engine or license diagnostic. */ }
        }
    }

    static object Inspect(string filename, string preview = "preview.png", bool createPreview = true)
    {
        HOperatorSet.ReadImage(out var input, Contract.Leaf(filename));
        using (input)
        {
            HOperatorSet.CountObj(input, out var count);
            using var imageCount = count;
            HOperatorSet.SelectObj(input, out var image, 1);
            using (image)
            {
                HOperatorSet.GetImageSize(image, out var width, out var height);
                HOperatorSet.GetImageType(image, out var type);
                HOperatorSet.CountChannels(image, out var channels);
                using (width)
                using (height)
                using (type)
                using (channels)
                {
                    int w = width.I, h = height.I;
                    double ratio = Math.Min(1, 1600.0 / Math.Max(w, h));
                    int previewWidth = Math.Max(1, (int)Math.Round(w * ratio));
                    int previewHeight = Math.Max(1, (int)Math.Round(h * ratio));
                    bool isHeightMap = type.S is "uint2" or "int2" or "int4" or "real";
                    double? minZ = null, maxZ = null;
                    if (isHeightMap)
                    {
                        try
                        {
                            HOperatorSet.GetDomain(image, out var dom);
                            using (dom)
                            {
                                HOperatorSet.MinMaxGray(dom, image, 0, out var gMin, out var gMax, out var gRange);
                                using (gMin) using (gMax) using (gRange)
                                {
                                    if (gMin.Length > 0) minZ = Math.Round(gMin.D, 4);
                                    if (gMax.Length > 0) maxZ = Math.Round(gMax.D, 4);
                                }
                            }
                        }
                        catch { }
                    }
                    if (createPreview)
                    {
                        HOperatorSet.ZoomImageSize(image, out var resized, previewWidth, previewHeight, "constant");
                        using (resized) WritePreview(resized, type.S, channels.I, preview);
                    }

                    return new { Width = w, Height = h, PixelType = type.S, Channels = channels.I,
                        ImageCount = count.I, PreviewWidth = createPreview ? previewWidth : 0, PreviewHeight = createPreview ? previewHeight : 0,
                        IsHeightMap = isHeightMap, MinZ = minZ, MaxZ = maxZ };
                }
            }
        }
    }

    static object CropPatch(string filename, CropSpec spec, string outputFile = "crop.png")
    {
        HOperatorSet.ReadImage(out var input, Contract.Leaf(filename));
        using (input)
        {
            HOperatorSet.SelectObj(input, out var image, 1);
            using (image)
            {
                HOperatorSet.GetImageSize(image, out var width, out var height);
                HOperatorSet.GetImageType(image, out var type);
                HOperatorSet.CountChannels(image, out var channels);
                using (width)
                using (height)
                using (type)
                using (channels)
                {
                    int w = width.I, h = height.I;
                    int r1 = Math.Clamp((int)Math.Floor(Math.Min(spec.Row1, spec.Row2)), 0, Math.Max(0, h - 1));
                    int c1 = Math.Clamp((int)Math.Floor(Math.Min(spec.Column1, spec.Column2)), 0, Math.Max(0, w - 1));
                    int r2 = Math.Clamp((int)Math.Ceiling(Math.Max(spec.Row1, spec.Row2)), r1, Math.Max(0, h - 1));
                    int c2 = Math.Clamp((int)Math.Ceiling(Math.Max(spec.Column1, spec.Column2)), c1, Math.Max(0, w - 1));
                    int cropW = Math.Max(1, c2 - c1 + 1);
                    int cropH = Math.Max(1, r2 - r1 + 1);
                    int maxSide = Math.Clamp(spec.MaxSide, 64, 4096);

                    HOperatorSet.CropRectangle1(image, out var cropped, r1, c1, r2, c2);
                    using (cropped)
                    {
                        double? minGray = null, maxGray = null, meanGray = null, stdGray = null;
                        try
                        {
                            HObject? statsImage = null;
                            try
                            {
                                HObject target = cropped;
                                if (channels.I > 1)
                                {
                                    HOperatorSet.AccessChannel(cropped, out statsImage, 1);
                                    target = statsImage;
                                }
                                if (type.S != "complex")
                                {
                                    HOperatorSet.GetDomain(target, out var domain);
                                    using (domain)
                                    {
                                        HOperatorSet.MinMaxGray(domain, target, 0, out var gMin, out var gMax, out var gRange);
                                        HOperatorSet.Intensity(domain, target, out var gMean, out var gStd);
                                        using (gMin) using (gMax) using (gRange) using (gMean) using (gStd)
                                        {
                                            if (gMin.Length > 0) minGray = Math.Round(gMin.D, 3);
                                            if (gMax.Length > 0) maxGray = Math.Round(gMax.D, 3);
                                            if (gMean.Length > 0) meanGray = Math.Round(gMean.D, 3);
                                            if (gStd.Length > 0) stdGray = Math.Round(gStd.D, 3);
                                        }
                                    }
                                }
                            }
                            finally { statsImage?.Dispose(); }
                        }
                        catch { /* Best-effort radiometric stats. */ }

                        double scale = Math.Min(1.0, (double)maxSide / Math.Max(cropW, cropH));
                        int outW = Math.Max(1, (int)Math.Round(cropW * scale));
                        int outH = Math.Max(1, (int)Math.Round(cropH * scale));
                        if (outW == cropW && outH == cropH)
                        {
                            WritePreview(cropped, type.S, channels.I, outputFile, spec.EnhanceContrast);
                        }
                        else
                        {
                            HOperatorSet.ZoomImageSize(cropped, out var resized, outW, outH, "constant");
                            using (resized) WritePreview(resized, type.S, channels.I, outputFile, spec.EnhanceContrast);
                        }
                        return new
                        {
                            ImageWidth = w, ImageHeight = h,
                            Row1 = r1, Column1 = c1, Row2 = r2, Column2 = c2,
                            OutputWidth = outW, OutputHeight = outH,
                            Scale = Math.Round(scale, 4),
                            PixelType = type.S, Channels = channels.I,
                            MinGray = minGray, MaxGray = maxGray, MeanGray = meanGray, StdGray = stdGray,
                            EnhanceContrast = spec.EnhanceContrast
                        };
                    }
                }
            }
        }
    }

    static object ReadPixelPatch(string filename, PixelPatchSpec spec)
    {
        HOperatorSet.ReadImage(out var input, Contract.Leaf(filename));
        using (input)
        {
            HOperatorSet.SelectObj(input, out var image, 1);
            using (image)
            {
                HOperatorSet.GetImageSize(image, out var width, out var height);
                HOperatorSet.GetImageType(image, out var type);
                HOperatorSet.CountChannels(image, out var channels);
                using (width) using (height) using (type) using (channels)
                {
                    int w = width.I, h = height.I, chCount = channels.I;
                    if (w <= 0 || h <= 0)
                        throw new PluginException("invalid_image", "Image has empty dimensions.");
                    int radius = Math.Clamp(spec.Radius, 0, 48);
                    int centerR = Math.Clamp(spec.Row, 0, h - 1);
                    int centerC = Math.Clamp(spec.Column, 0, w - 1);
                    int r1 = Math.Clamp(centerR - radius, 0, h - 1);
                    int c1 = Math.Clamp(centerC - radius, 0, w - 1);
                    int r2 = Math.Clamp(centerR + radius, r1, h - 1);
                    int c2 = Math.Clamp(centerC + radius, c1, w - 1);
                    int patchW = c2 - c1 + 1;
                    int patchH = r2 - r1 + 1;

                    int total = patchW * patchH;
                    int[] rows = new int[total];
                    int[] cols = new int[total];
                    int k = 0;
                    for (int r = r1; r <= r2; r++)
                        for (int c = c1; c <= c2; c++)
                        {
                            rows[k] = r;
                            cols[k] = c;
                            k++;
                        }

                    bool isFloat = type.S is "real" or "complex" or "direction";
                    double[][] values = new double[chCount][];
                    using var hRows = new HTuple(rows);
                    using var hCols = new HTuple(cols);

                    for (int ch = 1; ch <= chCount; ch++)
                    {
                        HObject target = image;
                        HObject? singleCh = null;
                        try
                        {
                            if (chCount > 1)
                            {
                                HOperatorSet.AccessChannel(image, out singleCh, ch);
                                target = singleCh;
                            }
                            HOperatorSet.GetGrayval(target, hRows, hCols, out var gVals);
                            using (gVals)
                            {
                                double[] arr = new double[total];
                                for (int i = 0; i < total; i++)
                                {
                                    double v = gVals[i].Type == HTupleType.INTEGER ? gVals[i].I : gVals[i].D;
                                    arr[i] = isFloat ? Math.Round(v, 4) : v;
                                }
                                values[ch - 1] = arr;
                            }
                        }
                        finally { singleCh?.Dispose(); }
                    }

                    return new
                    {
                        row1 = r1,
                        col1 = c1,
                        row2 = r2,
                        col2 = c2,
                        width = patchW,
                        height = patchH,
                        channels = chCount,
                        pixel_type = type.S,
                        values
                    };
                }
            }
        }
    }

    static void WritePreview(HObject image, string type, int channels, string filename = "preview.png", bool enhanceContrast = false)
    {
        HObject? firstChannel = null;
        HObject? magnitude = null;
        HObject? mapped = null;
        try
        {
            if (channels is not (1 or 3) || (channels == 3 && type != "byte"))
            {
                HOperatorSet.AccessChannel(image, out firstChannel, 1);
                image = firstChannel;
            }
            if (type == "complex")
            {
                HOperatorSet.ComplexToReal(image, out magnitude, out var imaginary); imaginary.Dispose();
                image = magnitude;
            }
            if (type != "byte" || enhanceContrast)
            {
                HOperatorSet.ScaleImageMax(image, out mapped);
                image = mapped;
            }
            HOperatorSet.WriteImage(image, "png", 0, filename);
        }
        finally
        {
            mapped?.Dispose();
            magnitude?.Dispose();
            firstChannel?.Dispose();
        }
    }

    static object LineProfile(string filename, LineProfileSpec spec)
    {
        HOperatorSet.ReadImage(out var input, Contract.Leaf(filename));
        using (input)
        {
            HOperatorSet.SelectObj(input, out var image, 1);
            using (image)
            {
                HOperatorSet.GetImageSize(image, out var width, out var height);
                HOperatorSet.CountChannels(image, out var channels);
                using (width) using (height) using (channels)
                {
                    HObject? ch1 = null;
                    try
                    {
                        HObject target = image;
                        if (channels.I > 1) { HOperatorSet.AccessChannel(image, out ch1, 1); target = ch1; }
                        int w = width.I, h = height.I;
                        double r1 = Math.Clamp(spec.Row1, 0, Math.Max(0, h - 1));
                        double c1 = Math.Clamp(spec.Column1, 0, Math.Max(0, w - 1));
                        double r2 = Math.Clamp(spec.Row2, 0, Math.Max(0, h - 1));
                        double c2 = Math.Clamp(spec.Column2, 0, Math.Max(0, w - 1));
                        double length = Math.Sqrt(Math.Pow(r2 - r1, 2) + Math.Pow(c2 - c1, 2));
                        int n = Math.Clamp((int)Math.Ceiling(length) + 1, 2, Math.Clamp(spec.MaxSamples, 8, 2048));
                        double[] rows = new double[n];
                        double[] cols = new double[n];
                        for (int i = 0; i < n; i++)
                        {
                            double t = n == 1 ? 0 : (double)i / (n - 1);
                            rows[i] = r1 + (r2 - r1) * t;
                            cols[i] = c1 + (c2 - c1) * t;
                        }
                        using var hRows = new HTuple(rows);
                        using var hCols = new HTuple(cols);
                        HTuple vals;
                        try { HOperatorSet.GetGrayvalInterpolated(target, hRows, hCols, "bilinear", out vals); }
                        catch
                        {
                            using var intRows = new HTuple(rows.Select(r => Math.Clamp((int)Math.Round(r), 0, h - 1)).ToArray());
                            using var intCols = new HTuple(cols.Select(c => Math.Clamp((int)Math.Round(c), 0, w - 1)).ToArray());
                            HOperatorSet.GetGrayval(target, intRows, intCols, out vals);
                        }
                        using (vals)
                        {
                            double[] grays = new double[vals.Length];
                            for (int i = 0; i < vals.Length; i++) grays[i] = vals[i].D;
                            double min = grays.Min(), max = grays.Max(), mean = grays.Average();
                            double variance = grays.Select(v => (v - mean) * (v - mean)).Average();
                            double std = Math.Sqrt(variance);
                            double contrast = max - min;
                            double snr = std > 1e-6 ? contrast / std : 0;
                            var samples = new object[grays.Length];
                            for (int i = 0; i < grays.Length; i++)
                                samples[i] = new
                                {
                                    dist = Math.Round(length * i / Math.Max(1, grays.Length - 1), 2),
                                    row = Math.Round(rows[i], 2),
                                    col = Math.Round(cols[i], 2),
                                    gray = Math.Round(grays[i], 3)
                                };
                            return new
                            {
                                row1 = r1, column1 = c1, row2 = r2, column2 = c2,
                                length_px = Math.Round(length, 2),
                                sample_count = grays.Length,
                                min = Math.Round(min, 3), max = Math.Round(max, 3),
                                mean = Math.Round(mean, 3), std = Math.Round(std, 3),
                                contrast = Math.Round(contrast, 3), snr = Math.Round(snr, 3),
                                samples
                            };
                        }
                    }
                    finally { ch1?.Dispose(); }
                }
            }
        }
    }

    static object RenderColormap(string filename, ColormapSpec spec, string outputFile = "colormap.png")
    {
        HOperatorSet.ReadImage(out var input, Contract.Leaf(filename));
        using (input)
        {
            HOperatorSet.SelectObj(input, out var image, 1);
            using (image)
            {
                HOperatorSet.GetImageSize(image, out var width, out var height);
                HOperatorSet.GetImageType(image, out var type);
                HOperatorSet.CountChannels(image, out var channels);
                using (width) using (height) using (type) using (channels)
                {
                    HObject? ch1 = null;
                    try
                    {
                        HObject src = image;
                        if (channels.I > 1) { HOperatorSet.AccessChannel(image, out ch1, 1); src = ch1; }
                        int w = width.I, h = height.I;
                        int maxSide = Math.Clamp(spec.MaxSide, 64, 4096);
                        double ratio = Math.Min(1.0, (double)maxSide / Math.Max(w, h));
                        int outW = Math.Max(1, (int)Math.Round(w * ratio));
                        int outH = Math.Max(1, (int)Math.Round(h * ratio));
                        HOperatorSet.ZoomImageSize(src, out var resized, outW, outH, "constant");
                        using (resized)
                        {
                            HOperatorSet.GetDomain(resized, out var dom);
                            double actualMin = 0, actualMax = 255;
                            using (dom)
                            {
                                HOperatorSet.MinMaxGray(dom, resized, 0, out var gMin, out var gMax, out var gRange);
                                using (gMin) using (gMax) using (gRange)
                                {
                                    if (gMin.Length > 0) actualMin = gMin.D;
                                    if (gMax.Length > 0) actualMax = gMax.D;
                                }
                            }
                            double zMin = spec.ZMin ?? actualMin;
                            double zMax = spec.ZMax ?? actualMax;
                            if (zMax <= zMin) zMax = zMin + 1e-6;
                            double mult = 255.0 / (zMax - zMin);
                            double add = -zMin * mult;
                            HOperatorSet.ScaleImage(resized, out var scaled, mult, add);
                            using (scaled)
                            {
                                HOperatorSet.ConvertImageType(scaled, out var byteImg, "byte");
                                using (byteImg)
                                {
                                    string map = (spec.Map ?? "turbo").Trim().ToLowerInvariant();
                                    if (map == "gray")
                                    {
                                        HOperatorSet.WriteImage(byteImg, "png", 0, outputFile);
                                    }
                                    else
                                    {
                                        HOperatorSet.GetImagePointer1(byteImg, out var ptr, out _, out var bw, out var bh);
                                        using (ptr) using (bw) using (bh)
                                        {
                                            int len = bw.I * bh.I;
                                            byte[] gray = new byte[len];
                                            Marshal.Copy(ptr.IP, gray, 0, len);
                                            byte[] rBuf = new byte[len], gBuf = new byte[len], bBuf = new byte[len];
                                            var (lutR, lutG, lutB) = BuildLut(map);
                                            for (int i = 0; i < len; i++)
                                            {
                                                byte v = gray[i];
                                                rBuf[i] = lutR[v]; gBuf[i] = lutG[v]; bBuf[i] = lutB[v];
                                            }
                                            var hR = GCHandle.Alloc(rBuf, GCHandleType.Pinned);
                                            var hG = GCHandle.Alloc(gBuf, GCHandleType.Pinned);
                                            var hB = GCHandle.Alloc(bBuf, GCHandleType.Pinned);
                                            try
                                            {
                                                HOperatorSet.GenImage3(out var rgb, "byte", bw.I, bh.I,
                                                    hR.AddrOfPinnedObject(), hG.AddrOfPinnedObject(), hB.AddrOfPinnedObject());
                                                using (rgb) HOperatorSet.WriteImage(rgb, "png", 0, outputFile);
                                            }
                                            finally { hR.Free(); hG.Free(); hB.Free(); }
                                        }
                                    }
                                    return new
                                    {
                                        map, width = w, height = h, output_width = outW, output_height = outH,
                                        pixel_type = type.S, actual_min_z = Math.Round(actualMin, 4),
                                        actual_max_z = Math.Round(actualMax, 4),
                                        z_min = Math.Round(zMin, 4), z_max = Math.Round(zMax, 4)
                                    };
                                }
                            }
                        }
                    }
                    finally { ch1?.Dispose(); }
                }
            }
        }
    }

    static (byte[] R, byte[] G, byte[] B) BuildLut(string map)
    {
        byte[] r = new byte[256], g = new byte[256], b = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            double x = i / 255.0;
            double cr, cg, cb;
            if (map == "jet")
            {
                cr = Math.Clamp(1.5 - Math.Abs(4 * x - 3), 0, 1);
                cg = Math.Clamp(1.5 - Math.Abs(4 * x - 2), 0, 1);
                cb = Math.Clamp(1.5 - Math.Abs(4 * x - 1), 0, 1);
            }
            else // Google Turbo colormap polynomial approximation
            {
                cr = Math.Clamp(0.13572138 + x * (4.61539260 + x * (-42.66032258 + x * (132.13108234 + x * (-152.94239396 + x * 59.28637943)))), 0, 1);
                cg = Math.Clamp(0.09140261 + x * (2.19418839 + x * (4.84296658 + x * (-14.18503333 + x * (4.27729857 + x * 2.82956604)))), 0, 1);
                cb = Math.Clamp(0.10667330 + x * (12.64194608 + x * (-60.58204836 + x * (110.36276771 + x * (-89.90310912 + x * 27.34824973)))), 0, 1);
            }
            r[i] = (byte)Math.Round(cr * 255);
            g[i] = (byte)Math.Round(cg * 255);
            b[i] = (byte)Math.Round(cb * 255);
        }
        return (r, g, b);
    }

    static object ExportDlHdict(DlExportSpec spec)
    {
        HOperatorSet.CreateDict(out var dlDataset);
        var sampleDicts = new List<HTuple>();
        try
        {
            HOperatorSet.SetDictTuple(dlDataset, "image_dir", spec.ImageDir);
            if (spec.ClassIds.Length > 0)
                HOperatorSet.SetDictTuple(dlDataset, "class_ids", new HTuple(spec.ClassIds));
            if (spec.ClassNames.Length > 0)
                HOperatorSet.SetDictTuple(dlDataset, "class_names", new HTuple(spec.ClassNames));
            var sampleHandles = new HTuple();
            foreach (var sample in spec.Samples)
            {
                HOperatorSet.CreateDict(out var sDict);
                sampleDicts.Add(sDict);
                HOperatorSet.SetDictTuple(sDict, "image_id", sample.ImageId);
                HOperatorSet.SetDictTuple(sDict, "image_file_name", sample.ImageFileName);
                if (!string.IsNullOrWhiteSpace(sample.AnomalyLabel))
                    HOperatorSet.SetDictTuple(sDict, "anomaly_label", sample.AnomalyLabel);
                if (!string.IsNullOrWhiteSpace(sample.SegmentationFileName))
                    HOperatorSet.SetDictTuple(sDict, "segmentation_file_name", sample.SegmentationFileName);
                if (sample.Bboxes is { Length: > 0 })
                {
                    HOperatorSet.SetDictTuple(sDict, "bbox_row1", new HTuple(sample.Bboxes.Select(b => b.Row1).ToArray()));
                    HOperatorSet.SetDictTuple(sDict, "bbox_col1", new HTuple(sample.Bboxes.Select(b => b.Column1).ToArray()));
                    HOperatorSet.SetDictTuple(sDict, "bbox_row2", new HTuple(sample.Bboxes.Select(b => b.Row2).ToArray()));
                    HOperatorSet.SetDictTuple(sDict, "bbox_col2", new HTuple(sample.Bboxes.Select(b => b.Column2).ToArray()));
                    HOperatorSet.SetDictTuple(sDict, "bbox_label_id", new HTuple(sample.Bboxes.Select(b => b.LabelId).ToArray()));
                }
                sampleHandles = sampleHandles.TupleConcat(sDict);
            }
            HOperatorSet.SetDictTuple(dlDataset, "samples", sampleHandles);
            string outFile = Contract.Leaf(spec.OutputFile);
            HOperatorSet.WriteDict(dlDataset, outFile, new HTuple(), new HTuple());
            return new
            {
                output_file = outFile,
                task_type = spec.TaskType,
                sample_count = spec.Samples.Length,
                bytes = new FileInfo(outFile).Length,
                sha256 = Contract.Hash(outFile)
            };
        }
        finally
        {
            foreach (var d in sampleDicts) d.Dispose();
            dlDataset.Dispose();
        }
    }

    static JobResult Probe(Job job)
    {
        Script(job);
        using var tuple = ReadTuple("version.tup");
#if HALCON_XL
        string variant = "xl";
        string engineVersion = typeof(HDevEngine).Assembly.GetName().Version!.ToString();
        string binary = Path.Combine(new HalconInstallation().NativeDirectory, "halconxl.dll");
#else
        string variant = "standard";
        string engineVersion = (job.Engine == "hscript" ? typeof(HScriptEngine) : typeof(HDevEngine)).Assembly
            .GetName().Version!.ToString();
        string binary = Path.Combine(new HalconInstallation().NativeDirectory, "halcon.dll");
#endif
        string? nativeVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(binary).ProductVersion;
        return new("completed", Data: new EngineProbe(job.Engine, variant, nativeVersion ?? tuple.S, engineVersion, "x64-win64"));
    }

    static Dictionary<string, object?> Script(Job job)
    {
        PrepareScript(job);
        ExecuteScript(job.Engine, job.Script!);
        return (job.Outputs ?? []).Where(output => output.Type is "tuple" or "series")
            .ToDictionary(output => output.Name, output => (object?)TupleValues(output.Name));
    }

    static JobResult PrepareOnly(Job job)
    {
        PrepareScript(job);
        return new("not_executed", Message: "Inputs and selection bindings prepared; native source has not been executed.");
    }

    static void PrepareScript(Job job)
    {
        VerifyInputs(job);
        if (job.Image is not null)
            WriteTuple("image.tup", new HTuple(job.Image));
        Contract.Write("inputs.json", job.Inputs ?? []);
        using (var inputs = new HTuple((job.Inputs ?? []).SelectMany(i => new[] { i.Name, i.File }).ToArray()))
            HOperatorSet.WriteTuple(inputs, "inputs.tup");
        foreach (var input in job.Inputs ?? [])
            WriteTuple("input-" + Contract.Leaf(input.Name) + ".tup", new HTuple(input.File));
        if (job.Bindings?.Length > 0)
            HOperatorSet.SetSystem("clip_region", "false");
        foreach (var binding in job.Bindings ?? [])
            WriteSelection(binding);
        Contract.WritePretty("parameters.json", job.Parameters ?? JsonSerializer.SerializeToElement(new { }));
        Contract.Write("references.json", new { job.Bindings, job.Templates, job.Search, job.Exclude });
    }

    static JobResult RunScript(Job job)
    {
        var totalSw = Stopwatch.StartNew();
        var prepSw = Stopwatch.StartNew();
        PrepareScript(job);
        prepSw.Stop();
        var scriptSw = Stopwatch.StartNew();
        ExecuteScript(job.Engine, job.Script!);
        scriptSw.Stop();
        var renderSw = Stopwatch.StartNew();
        var values = (job.Outputs ?? []).Where(output => output.Type is "tuple" or "series")
            .ToDictionary(output => output.Name, output => (object?)TupleValues(output.Name));
        var files = Artifacts((job.Outputs ?? []).Select(output => (output.Name, output.Type))).ToList();
        List<object> objects = [];
        List<object> items = [];
        int index = 0;
        foreach (var output in job.Outputs ?? [])
        {
            string preview = $"display-{++index}.png";
            switch (output.Type)
            {
                case "image":
                    Inspect(output.Name, preview);
                    break;
                case "region":
                case "xld":
                    HOperatorSet.ReadObject(out var geometry, output.Name);
                    using (geometry)
                    {
                        HOperatorSet.CountObj(geometry, out var count);
                        using (count)
                            for (int i = 1; i <= count.I; i++)
                            {
                                HOperatorSet.SelectObj(geometry, out var item, i);
                                using (item)
                                {
                                    HTuple top, left, bottom, right;
                                    if (output.Type == "region")
                                        HOperatorSet.SmallestRectangle1(item, out top, out left, out bottom, out right);
                                    else
                                        HOperatorSet.SmallestRectangle1Xld(item, out top, out left, out bottom, out right);
                                    using (top) using (left) using (bottom) using (right)
                                        objects.Add(new { id = job.Id + "/" + output.Name + "#" + i,
                                            artifact = output.Name, index = i, type = output.Type,
                                            bounds = new { top = top.D, left = left.D, bottom = bottom.D, right = right.D } });
                                }
                            }
                    }
                    string? background = output.OverlayOn is null ? job.Image :
                        job.Inputs?.SingleOrDefault(i => i.Name == output.OverlayOn && i.Kind == "image")?.File;
                    if (background is null)
                        throw new PluginException("overlay_image_required", "Declare an input image to render the geometric result.");
                    if ((output.LabelRows is null) != (output.LabelColumns is null))
                        throw new PluginException("invalid_labels", "Declare both labelRows and labelColumns tuple outputs.");
                    if (output.LabelRows is not null)
                    {
                        using var rows = ReadTuple(Contract.Leaf(output.LabelRows));
                        using var columns = ReadTuple(Contract.Leaf(output.LabelColumns!));
                        if (rows.Length != columns.Length) throw new PluginException("invalid_labels", "Label coordinates must have equal lengths.");
                        for (int i = 0; i < rows.Length; i++)
                            items.Add(new { id = job.Id + "/" + output.Name + "@" + (i + 1), index = i + 1,
                                artifact = output.Name, row = rows[i].D, column = columns[i].D });
                    }
                    RenderOverlay(background, [output.Name], output.Type, preview, output.LabelRows, output.LabelColumns);
                    break;
                case "series":
                    RenderSeries(output.Name, preview);
                    break;
                default:
                    continue;
            }
            files.Add(new(preview, "preview", new FileInfo(preview).Length, Contract.Hash(preview), output.Name));
        }
        renderSw.Stop();
        totalSw.Stop();
        double peakMb = 0;
        try { peakMb = Math.Round(Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0), 1); } catch { }
        values["_profile"] = new
        {
            prepare_ms = Math.Round(prepSw.Elapsed.TotalMilliseconds, 2),
            script_ms = Math.Round(scriptSw.Elapsed.TotalMilliseconds, 2),
            render_ms = Math.Round(renderSw.Elapsed.TotalMilliseconds, 2),
            total_ms = Math.Round(totalSw.Elapsed.TotalMilliseconds, 2),
            peak_memory_mb = peakMb
        };
        if (objects.Count > 0)
            values["_objects"] = objects;
        if (items.Count > 0) values["_items"] = items;
        return new("completed", Data: values, Artifacts: files.ToArray());
    }

    static void WriteSelection(SelectionBinding binding)
    {
        HOperatorSet.GetSystem("clip_region", out var clipping);
        using (clipping)
        {
            HOperatorSet.SetSystem("clip_region", "false");
            try { WriteUnclippedSelection(binding); }
            finally { HOperatorSet.SetSystem("clip_region", clipping); }
        }
    }

    static void WriteUnclippedSelection(SelectionBinding binding)
    {
        var g = binding.Selection.Geometry;
        string name = "binding-" + Contract.Leaf(binding.Name);
        var values = new List<object> { g.Shape, g.Row, g.Column, g.Angle, g.HalfWidth, g.HalfHeight };
        values.AddRange((g.Points ?? []).SelectMany(p => new object[] { p.Row, p.Column }));
        WriteTuple(name + ".tup", new HTuple(values.ToArray()));
        HObject region;
        switch (g.Shape)
        {
            case "point":
                HOperatorSet.GenRegionPoints(out region, g.Row, g.Column);
                break;
            case "line":
                HOperatorSet.GenRegionLine(out region, g.Points![0].Row, g.Points[0].Column,
                    g.Points[1].Row, g.Points[1].Column);
                break;
            case "polygon":
                using (var rows = new HTuple(g.Points!.Select(p => p.Row).ToArray()))
                using (var columns = new HTuple(g.Points!.Select(p => p.Column).ToArray()))
                    HOperatorSet.GenRegionPolygonFilled(out region, rows, columns);
                break;
            default:
                HOperatorSet.GenRectangle2(out region, g.Row, g.Column, g.Angle, g.HalfWidth, g.HalfHeight);
                break;
        }
        using (region)
            HOperatorSet.WriteObject(region, name + ".hobj");
    }

    static void RenderOverlay(string background, string[] geometryFiles, string kind, string destination,
        string? labelRows = null, string? labelColumns = null)
    {
        string temporary = "display-base.png";
        // The display conversion has its own file and never changes the original input.
        var info = JsonSerializer.SerializeToElement(Inspect(background, temporary), Contract.Json);
        double sx = (double)info.GetProperty("preview_width").GetInt32() / info.GetProperty("width").GetInt32();
        double sy = (double)info.GetProperty("preview_height").GetInt32() / info.GetProperty("height").GetInt32();
        HOperatorSet.ReadImage(out var display, temporary);
        HObject rgb;
        using (display)
        {
            HOperatorSet.CountChannels(display, out var channels);
            using (channels)
            {
                if (channels.I == 3)
                    HOperatorSet.CopyImage(display, out rgb);
                else
                {
                    HOperatorSet.CopyImage(display, out var second);
                    HOperatorSet.CopyImage(display, out var third);
                    using (second) using (third)
                        HOperatorSet.Compose3(display, second, third, out rgb);
                }
            }
        }
        try
        {
            using var green = new HTuple(new[] { 50, 240, 130 });
            foreach (string file in geometryFiles)
            {
                HOperatorSet.ReadObject(out var geometry, Contract.Leaf(file));
                using (geometry)
                {
                    HOperatorSet.CountObj(geometry, out var objCount);
                    using (objCount)
                    {
                        if (objCount.I == 0) continue;
                    }
                    HObject painted;
                    if (kind == "xld")
                    {
                        // paint_xld fills closed contours. Rasterize their open paths instead.
                        HOperatorSet.CountObj(geometry, out var count);
                        using (count)
                        {
                            HOperatorSet.GenEmptyRegion(out var lines);
                            try
                            {
                                for (int i = 1; i <= count.I; i++)
                                {
                                    HOperatorSet.SelectObj(geometry, out var contour, i);
                                    using (contour)
                                    {
                                        HOperatorSet.GetContourXld(contour, out var rows, out var columns);
                                        using (rows) using (columns)
                                        {
                                            using var scaledRows = rows * sy;
                                            using var scaledColumns = columns * sx;
                                            HOperatorSet.GenRegionPolygon(out var line, scaledRows, scaledColumns);
                                            using (line)
                                            {
                                                HOperatorSet.Union2(lines, line, out var combined);
                                                lines.Dispose(); lines = combined;
                                            }
                                        }
                                    }
                                }
                                HOperatorSet.PaintRegion(lines, rgb, out painted, green, "fill");
                            }
                            finally { lines.Dispose(); }
                        }
                    }
                    else
                    {
                        HOperatorSet.ZoomRegion(geometry, out var scaled, sx, sy);
                        using (scaled) HOperatorSet.PaintRegion(scaled, rgb, out painted, green, "margin");
                    }
                    rgb.Dispose();
                    rgb = painted;
                }
            }
            if (labelRows is not null) PaintLabels(ref rgb, labelRows, labelColumns!, sy, sx);
            HOperatorSet.WriteImage(rgb, "png", 0, destination);
        }
        finally
        {
            rgb.Dispose();
            File.Delete(temporary);
        }
    }

    static void PaintLabels(ref HObject image, string rowFile, string columnFile, double sy, double sx)
    {
        string[] glyphs = ["111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
            "111100111001111", "111100111101111", "111001001001001", "111101111101111", "111101111001111"];
        using var rows = ReadTuple(Contract.Leaf(rowFile));
        using var columns = ReadTuple(Contract.Leaf(columnFile));
        if (rows.Length != columns.Length) throw new PluginException("invalid_labels", "Label coordinates must be paired.");
        using var ink = new HTuple(new[] { 255, 255, 255 });
        using var background = new HTuple(new[] { 15, 25, 30 });
        for (int i = 0; i < rows.Length; i++)
        {
            if (!double.IsFinite(rows[i].D) || !double.IsFinite(columns[i].D))
                throw new PluginException("invalid_labels", "Label coordinates must be finite.");
            int top = (int)Math.Round(rows[i].D * sy) + 6, left = (int)Math.Round(columns[i].D * sx) + 6;
            string label = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            HOperatorSet.GenRectangle1(out var box, top - 3, left - 3, top + 16, left + label.Length * 12);
            using (box)
            {
                HOperatorSet.PaintRegion(box, image, out var withBox, background, "fill");
                image.Dispose(); image = withBox;
            }
            List<int> pixelRows = [], pixelColumns = [];
            for (int c = 0; c < label.Length; c++)
                for (int p = 0; p < 15; p++)
                    if (glyphs[label[c] - '0'][p] == '1')
                        for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++)
                        { pixelRows.Add(top + p / 3 * 3 + y); pixelColumns.Add(left + c * 12 + p % 3 * 3 + x); }
            using var rr = new HTuple(pixelRows.ToArray()); using var cc = new HTuple(pixelColumns.ToArray());
            HOperatorSet.GenRegionPoints(out var digits, rr, cc);
            using (digits)
            {
                HOperatorSet.PaintRegion(digits, image, out var painted, ink, "fill");
                image.Dispose(); image = painted;
            }
        }
    }

    static void RenderSeries(string filename, string destination)
    {
        using var tuple = ReadTuple(filename);
        var values = Enumerable.Range(0, tuple.Length).Select(i => tuple[i].D).ToArray();
        if (values.Any(v => !double.IsFinite(v)))
            throw new PluginException("invalid_series", "A series preview requires finite numeric values.");
        HOperatorSet.GenImageConst(out var canvas, "byte", 800, 320);
        using (canvas)
        {
            if (values.Length < 2)
            {
                HOperatorSet.WriteImage(canvas, "png", 0, destination);
                return;
            }
            double min = values.Min(), range = Math.Max(values.Max() - min, 1e-12);
            using var rows = new HTuple(values.Select(v => 290 - (v - min) / range * 260).ToArray());
            using var columns = new HTuple(Enumerable.Range(0, values.Length).Select(i => 30.0 + i * 740.0 / (values.Length - 1)).ToArray());
            HOperatorSet.GenContourPolygonXld(out var graph, rows, columns);
            using (graph)
            {
                HOperatorSet.PaintXld(graph, canvas, out var painted, 240);
                using (painted)
                    HOperatorSet.WriteImage(painted, "png", 0, destination);
            }
        }
    }

    static void ExecuteScript(string engine, string script)
    {
        string path = Path.GetFullPath(Contract.Leaf(script));
        switch (engine)
        {
            case "hscript":
#if HALCON_XL
                throw new PluginException("xl_hscript_unsupported",
                    "HALCON 26.11 XL supports HDevelop (.hdev) only; MVTec does not provide an XL build of HScriptEngine. Switch this task to HDevelop (.hdev) for XL execution.");
#else
                using (var runtime = new HScriptEngine())
                {
                    var dependencies = new List<HScriptDocument>();
                    try
                    {
                        foreach (string dependency in Directory.EnumerateFiles(Directory.GetCurrentDirectory(), "*.hscript")
                            .Where(file => file != path))
                            dependencies.Add(runtime.CreateDocumentFromString(File.ReadAllText(dependency), dependency));
                        using var document = runtime.CreateDocumentFromString(File.ReadAllText(path), path);
                        using var procedure = document.GetProcedure("main");
                        using var call = procedure.CreateCall();
                        call.Execute();
                    }
                    finally
                    {
                        foreach (var dependency in dependencies)
                            dependency.Dispose();
                    }
                }
                break;
#endif
            case "hdev":
                using (var runtime = new HDevEngine())
                {
                    runtime.SetProcedurePath(Directory.GetCurrentDirectory());
                    using var program = new HDevProgram(path);
                    using var call = new HDevProgramCall(program);
                    call.Execute();
                }
                break;
            default:
                throw new PluginException("engine_unsupported", $"Unsupported engine: {engine}.");
        }
    }

    static JobResult Matching(Job job)
    {
        VerifyInputs(job);
        List<Detection> detections = [];
        List<(string, string)> artifacts = [];
        for (int i = 0; i < job.Templates!.Length; i++)
        {
            var roi = job.Templates[i];
            var model = job.Models![i];
            var shape = job.Shape!;
            string modelFile = Contract.Leaf(model.Id + ".shm");
            string reference = roi.ImageId == job.ImageInfo!.Id ? job.Image! :
                Directory.EnumerateFiles(".", "reference-" + roi.ImageId + ".*").Select(Path.GetFileName).Single()!;
            WriteTuple("image.tup", new HTuple(job.Image!));
            WriteTuple("template-image.tup", new HTuple(reference));
            WriteTuple("golden.tup", new HTuple(new[] { roi.Geometry.Row, roi.Geometry.Column,
                roi.Geometry.Angle, roi.Geometry.HalfWidth, roi.Geometry.HalfHeight }));
            using (var settings = new HTuple(new object[] { modelFile, File.Exists(modelFile) ? 1 : 0,
                shape.MinScore, shape.MaxOverlap, shape.Contrast, shape.MinContrast, shape.DarkThreshold ?? 0 }))
                HOperatorSet.WriteTuple(settings, "shape.tup");

            ExecuteScript(job.Engine, job.Script!);
            artifacts.Add((modelFile, "shape_model"));

            using var rows = ReadTuple("rows.tup");
            using var columns = ReadTuple("columns.tup");
            using var angles = ReadTuple("angles.tup");
            using var scores = ReadTuple("scores.tup");
            if (rows.Length != columns.Length || rows.Length != angles.Length || rows.Length != scores.Length)
                throw new PluginException("invalid_output", "Matching row, column, angle and score tuple lengths differ.");
            for (int match = 0; match < rows.Length; match++)
            {
                double row = rows[match].D, column = columns[match].D;
                if ((job.Search!.Length > 0 && !job.Search.Any(r => r.Geometry.Contains(row, column))) ||
                    job.Exclude!.Any(r => r.Geometry.Contains(row, column)))
                    continue;

                string file = $"contour-{i + 1}-{match + 1}.hobj";
                File.Move($"match-{match + 1}.hobj", file, overwrite: true);
                artifacts.Add((file, "xld"));
                detections.Add(new($"M{i + 1}D{match + 1}", model.Id, row, column,
                    angles[match].D, scores[match].D, file, ReadContours(file)));
            }
        }
        foreach (string file in Directory.EnumerateFiles(".", "match-*.hobj"))
            File.Delete(file);

        Contract.Write("detections.json", detections);
        artifacts.Add(("detections.json", "result"));
        RenderOverlay(job.Image!, artifacts.Where(a => a.Item2 == "xld").Select(a => a.Item1).ToArray(), "xld", "matching-preview.png");
        var resultArtifacts = Artifacts(artifacts).Append(new Artifact("matching-preview.png", "preview",
            new FileInfo("matching-preview.png").Length, Contract.Hash("matching-preview.png"), "detections.json")).ToArray();
        return new("completed", Data: new { Detections = detections },
            Algorithm: detections.Count > 0 ? "matched" : "no_match", Artifacts: resultArtifacts);
    }

    static Position[][] ReadContours(string path)
    {
        HOperatorSet.ReadObject(out var contours, path);
        using (contours)
        {
            HOperatorSet.CountObj(contours, out var count);
            using (count)
            {
                var result = new Position[count.I][];
                for (int i = 0; i < result.Length; i++)
                {
                    HOperatorSet.SelectObj(contours, out var segment, i + 1);
                    using (segment)
                    {
                        HOperatorSet.GetContourXld(segment, out var rows, out var columns);
                        using (rows)
                        using (columns)
                            result[i] = Enumerable.Range(0, rows.Length)
                                .Select(index => new Position(rows[index].D, columns[index].D)).ToArray();
                    }
                }
                return result;
            }
        }
    }

    static void VerifyInputs(Job job)
    {
        if (job.ScriptSha256 is not null && Contract.Hash(Contract.Leaf(job.Script!)) != job.ScriptSha256)
            throw new PluginException("script_hash_mismatch", "The saved script differs from its declared version.");
        if (job.ImageInfo is not null && Contract.Hash(Contract.Leaf(job.Image!)) != job.ImageInfo.Sha256)
            throw new PluginException("image_hash_mismatch", "The original image differs from its declared SHA-256.");
        foreach (var input in job.Inputs ?? [])
            if (Contract.Hash(Contract.Leaf(input.File)) != input.Sha256)
                throw new PluginException("input_hash_mismatch", "An input differs from the captured snapshot.");
    }

    static void WriteTuple(string name, HTuple tuple)
    {
        using (tuple)
            HOperatorSet.WriteTuple(tuple, name);
    }

    static HTuple ReadTuple(string name)
    {
        HOperatorSet.ReadTuple(Contract.Leaf(name), out var tuple);
        return tuple;
    }

    static object[] TupleValues(string name)
    {
        using var tuple = ReadTuple(name);
        return Enumerable.Range(0, tuple.Length).Select<int, object>(i =>
        {
            var element = tuple[i];
            return element.Type switch
            {
                HTupleType.INTEGER or HTupleType.LONG => element.L,
                HTupleType.DOUBLE when double.IsFinite(element.D) => element.D,
                HTupleType.DOUBLE => element.D.ToString(System.Globalization.CultureInfo.InvariantCulture),
                HTupleType.STRING => element.S,
                _ => throw new PluginException("invalid_output", "Only integers, reals and strings can be persisted as tuple values.")
            };
        }).ToArray();
    }

    static Artifact[] Artifacts(IEnumerable<(string Name, string Kind)> files) =>
        files.Select(file =>
        {
            string name = Contract.Leaf(file.Name);
            return new Artifact(name, file.Kind, new FileInfo(name).Length, Contract.Hash(name));
        }).ToArray();
}
