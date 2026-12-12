using System.IO.Pipes;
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
        Console.Error.WriteLine("Usage: HalconPlugin.Worker replay <project.json>");
        return 2;
    }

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
                    if (createPreview)
                    {
                        HOperatorSet.ZoomImageSize(image, out var resized, previewWidth, previewHeight, "constant");
                        using (resized) WritePreview(resized, type.S, channels.I, preview);
                    }

                    return new { Width = w, Height = h, PixelType = type.S, Channels = channels.I,
                        ImageCount = count.I, PreviewWidth = createPreview ? previewWidth : 0, PreviewHeight = createPreview ? previewHeight : 0 };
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
        var values = Script(job);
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
