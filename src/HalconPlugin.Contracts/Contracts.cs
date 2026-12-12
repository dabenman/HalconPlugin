using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace HalconPlugin;

public static class Contract
{
    public const int Version = 2;
    public const int StandardMaxDimension = 32768;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static readonly JsonSerializerOptions PrettyJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Id() => Guid.NewGuid().ToString("N");
    public static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ??
        throw new InvalidDataException($"Missing {typeof(T).Name} in {Path.GetFileName(path)}.");

    public static void Write<T>(string path, T value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json));

    public static void WritePretty<T>(string path, T value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, PrettyJson));

    public static JsonElement? NormalizeParameterObject(JsonElement? parameters)
    {
        if (parameters is null || parameters.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (parameters.Value.ValueKind != JsonValueKind.Object)
            throw new PluginException("invalid_parameters", "Parameters must be a JSON object.");
        return parameters.Value.Clone();
    }

    public static JsonElement? MergeParameters(JsonElement? baseParameters, JsonElement? overrides, bool replaceAll = false)
    {
        var normalizedBase = NormalizeParameterObject(baseParameters);
        var normalizedOverrides = NormalizeParameterObject(overrides);
        if (replaceAll)
            return normalizedOverrides ?? JsonSerializer.SerializeToElement(new { });
        if (normalizedBase is null)
            return normalizedOverrides;
        if (normalizedOverrides is null)
            return normalizedBase;
        var merged = new JsonObject();
        foreach (var property in normalizedBase.Value.EnumerateObject())
            merged[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        foreach (var property in normalizedOverrides.Value.EnumerateObject())
            merged[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        return JsonSerializer.SerializeToElement(merged);
    }

    public static string Leaf(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 160 ||
            Regex.IsMatch(name, @"[<>:""/\\|?*\p{Cc}]") || name.Trim().TrimEnd('.') != name ||
            Regex.IsMatch(name.Split('.')[0], @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])$", RegexOptions.IgnoreCase))
            throw new PluginException("invalid_file_name", "Use a plain file name inside the job directory.");
        return name;
    }
}

public sealed class PluginException(string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
}

public record Geometry(double Row = 0, double Column = 0, double HalfWidth = 0, double HalfHeight = 0,
    double Angle = 0, string Shape = "rectangle", Position[]? Points = null)
{
    public bool Contains(double row, double column)
    {
        if (Shape == "point")
            return Math.Abs(Row - row) <= 0.5 && Math.Abs(Column - column) <= 0.5;
        if (Shape == "line")
            return DistanceToSegment(new(row, column), Points![0], Points[1]) <= 0.5;
        if (Shape == "polygon")
        {
            bool inside = false;
            for (int i = 0, j = Points!.Length - 1; i < Points.Length; j = i++)
            {
                var a = Points[j];
                var b = Points[i];
                if (DistanceToSegment(new(row, column), a, b) < 0.001)
                    return true;
                if ((a.Row > row) != (b.Row > row) &&
                    column < (b.Column - a.Column) * (row - a.Row) / (b.Row - a.Row) + a.Column)
                    inside = !inside;
            }
            return inside;
        }
        double x = column - Column, y = row - Row;
        double cos = Math.Cos(Angle), sin = Math.Sin(Angle);
        return Math.Abs(x * cos - y * sin) <= HalfWidth && Math.Abs(x * sin + y * cos) <= HalfHeight;
    }

    public void Validate(int width, int height)
    {
        if (Shape is "point" or "line" or "polygon")
        {
            Position[] vertices = Shape == "point" ? [new(Row, Column)] : Points ?? [];
            int minimum = Shape == "point" ? 1 : Shape == "line" ? 2 : 3;
            if (vertices.Length < minimum || (Shape == "line" && vertices.Length != 2) ||
                vertices.Any(p => !double.IsFinite(p.Row) || !double.IsFinite(p.Column) ||
                    p.Row < 0 || p.Row > height - 1 || p.Column < 0 || p.Column > width - 1) ||
                vertices.Distinct().Count() < minimum)
                throw new PluginException("invalid_roi", "Choose distinct points inside the original image.");
            if (Shape == "polygon")
            {
                double twiceArea = 0;
                for (int i = 0; i < vertices.Length; i++)
                {
                    var a = vertices[i];
                    var b = vertices[(i + 1) % vertices.Length];
                    twiceArea += a.Column * b.Row - b.Column * a.Row;
                }
                if (Math.Abs(twiceArea) < 0.01)
                    throw new PluginException("invalid_roi", "The polygon must enclose an area.");
            }
            return;
        }
        if (Shape is not ("rectangle" or "rotated_rectangle") || (Shape == "rectangle" && Angle != 0) ||
            new[] { Row, Column, HalfWidth, HalfHeight, Angle }.Any(v => !double.IsFinite(v)) ||
            HalfWidth < 0.5 || HalfHeight < 0.5 || Math.Abs(Angle) > Math.PI)
            throw new PluginException("invalid_roi", "Use a rectangle of at least one pixel and a finite angle in radians.");

        double x = Math.Abs(Math.Cos(Angle)) * HalfWidth + Math.Abs(Math.Sin(Angle)) * HalfHeight;
        double y = Math.Abs(Math.Sin(Angle)) * HalfWidth + Math.Abs(Math.Cos(Angle)) * HalfHeight;
        if (Column - x < -0.01 || Column + x > width - 1 + 0.01 ||
            Row - y < -0.01 || Row + y > height - 1 + 0.01)
            throw new PluginException("invalid_roi", "Keep all four ROI corners inside the original image.");
    }

    static double DistanceToSegment(Position point, Position a, Position b)
    {
        double dx = b.Column - a.Column, dy = b.Row - a.Row;
        double lengthSquared = dx * dx + dy * dy;
        double t = lengthSquared == 0 ? 0 : Math.Clamp(
            ((point.Column - a.Column) * dx + (point.Row - a.Row) * dy) / lengthSquared, 0, 1);
        return Math.Sqrt(Math.Pow(point.Column - a.Column - t * dx, 2) + Math.Pow(point.Row - a.Row - t * dy, 2));
    }
}

public record ImageInfo(string Id, string Code, string Name, string Source, string Sha256, int Width, int Height,
    string PixelType, int Channels, int ImageCount, int PreviewWidth, int PreviewHeight, bool RequiresXl = false);

public record Roi(string Id, string ImageId, string Code, string Name, string Role, Geometry Geometry,
    int Revision, int? ConfirmedRevision, bool Deleted = false)
{
    public bool Confirmed => !Deleted && ConfirmedRevision == Revision;
}

public record Feedback(string Id, string RunId, string Kind, string? DetectionId, Geometry? Area, string? Note);
public record Position(double Row, double Column);
public record Detection(string DetectionId, string ModelId, double Row, double Column, double Angle,
    double Score, string ContourArtifact, Position[][] Contours);
public record Artifact(string Name, string Kind, long Bytes, string Sha256, string? Source = null);
public record Output(string Name, string Type, string? OverlayOn = null, string? LabelRows = null, string? LabelColumns = null);
public record ShapeOptions(double MinScore = 0.55, double MaxOverlap = 0.5, int Contrast = 30, int MinContrast = 10, int? DarkThreshold = null);
public record ModelSnapshot(string Id, string Engine, string ImageId, string RoiId, int Revision, string TrainingKey, bool Stale = false);
public record CropSpec(double Row1, double Column1, double Row2, double Column2, int MaxSide = 1600, bool EnhanceContrast = false);
public record PixelPatchSpec(int Row, int Column, int Radius = 16);
public record LineProfileSpec(double Row1, double Column1, double Row2, double Column2, int MaxSamples = 512);
public record ColormapSpec(string Map = "turbo", double? ZMin = null, double? ZMax = null, int MaxSide = 1600);
public record DlBboxSample(double Row1, double Column1, double Row2, double Column2, int LabelId);
public record DlSampleSpec(int ImageId, string ImageFileName, string? AnomalyLabel = null,
    string? SegmentationFileName = null, DlBboxSample[]? Bboxes = null);
public record DlExportSpec(string TaskType, string OutputFile, string ImageDir, int[] ClassIds, string[] ClassNames,
    DlSampleSpec[] Samples);
public record CropPatchInfo(string ImageId, int ImageWidth, int ImageHeight, int Row1, int Column1, int Row2, int Column2,
    int OutputWidth, int OutputHeight, double Scale, string PixelType, int Channels,
    double? MinGray, double? MaxGray, double? MeanGray, double? StdGray, bool EnhanceContrast);
public record Job(int SchemaVersion, string Id, string Kind, string Engine = "hscript", string? Script = null,
    string? Image = null, ImageInfo? ImageInfo = null, Roi[]? Templates = null, Roi[]? Search = null,
    Roi[]? Exclude = null, ShapeOptions? Shape = null, ModelSnapshot[]? Models = null, Output[]? Outputs = null,
    JsonElement? Parameters = null, string[]? Dependencies = null, string? ScriptSha256 = null, int TimeoutSeconds = 120,
    JobInput[]? Inputs = null, SelectionBinding[]? Bindings = null, string? ScriptVersionId = null, bool Preview = true,
    string Variant = "standard", CropSpec? Crop = null, LineProfileSpec? LineProfile = null,
    ColormapSpec? Colormap = null, DlExportSpec? DlExport = null, PixelPatchSpec? PixelPatch = null);
public record JobResult(string State, string? Code = null, string? Message = null, object? Data = null,
    string? Algorithm = null, string Verification = "not_evaluated", Artifact[]? Artifacts = null);
public record Run(string Id, string SessionId, DateTimeOffset Created, Job Input, JobResult Result);
public record Session(string Id, string Name, string PreviewPolicy, bool Closed = false);
public record SessionView(Session Session, ImageInfo[] Images, Roi[] Rois, RunSummary[] Runs, ModelSnapshot[] Models,
    Feedback[] Feedback);
public record RunSummary(string Id, string Status, string? Algorithm, DateTimeOffset Created, string? ImageId, string Variant = "standard");
public record EngineProbe(string Engine, string Variant, string? NativeVersion, string? ManagedVersion, string Architecture);
