using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task HalconXlAutoSwitchesForHugeImagesRuntimeOverflowAndExplicitMode()
    {
        await using var client = Open("v3-xl");
        await client.Start();

        // 1. Live environment probe reports HDev XL available
        var env = await client.Tool("halcon_get_environment", new { });
        var xl = env.GetProperty("xl");
        Assert.True(xl.GetProperty("native_present").GetBoolean());
        Assert.True(xl.GetProperty("worker_present").GetBoolean());
        Assert.True(xl.GetProperty("available").GetBoolean());
        Assert.Equal("hdev_supported", Get(xl, "execution"));
        Assert.Equal(32768, xl.GetProperty("auto_threshold_px").GetInt32());
        Assert.Contains(env.GetProperty("engines").EnumerateArray(),
            e => Get(e, "engine") == "hdev" && Get(e, "variant") == "xl" && e.GetProperty("available").GetBoolean());

        // 2. Create a REAL 34000 x 32 grayscale PNG (> 32768 Standard limit) with a bright target at col 33500..33600
        string hugePath = Path.Combine(Evidence, "huge-34000x32-" + Contract.Id() + ".png");
        WriteGrayscalePng(hugePath, 34000, 32, (x, y) => (x >= 33500 && x < 33600 && y >= 8 && y < 24) ? (byte)240 : (byte)20);

        string sid = Get(await client.Tool("halcon_create_session", new { name = "HALCON XL Auto Switch" }), "id");
        var hugeImage = await client.Tool("halcon_import_image", new { sessionId = sid, path = hugePath, preview = true });
        Assert.Equal(34000, hugeImage.GetProperty("width").GetInt32());
        Assert.Equal(32, hugeImage.GetProperty("height").GetInt32());
        Assert.True(hugeImage.GetProperty("requires_xl").GetBoolean());
        string hugeImageId = Get(hugeImage, "id");

        // 3. Save parameterized HDevelop script and run with variant="auto" -> auto-routes to XL
        var saved = await client.Tool("halcon_save_script", new
        {
            sessionId = sid,
            engine = "hdev",
            name = "xl_measure.hdev",
            sourceFormat = "body",
            userFormatStatement = "Use hdev",
            defaultParameters = new { min_gray = 180 },
            script = """
                MinGray := 180
                ParamFile := 'parameters.json'
                file_exists (ParamFile, HasParamFile)
                if (HasParamFile)
                    try
                        read_dict (ParamFile, 'convert_json_arrays_to', 'tuple_if_possible', ParamDict)
                        get_dict_param (ParamDict, 'key_exists', 'min_gray', HasKey)
                        if (HasKey)
                            get_dict_tuple (ParamDict, 'min_gray', RawVal)
                            tuple_is_int (RawVal, IsInt)
                            if (|RawVal| == 1 and IsInt)
                                MinGray := RawVal
                            endif
                        endif
                    catch (Err)
                    endtry
                endif
                read_tuple ('input-source.tup', ImageFile)
                read_image (Image, ImageFile)
                get_image_size (Image, Width, Height)
                threshold (Image, Bright, MinGray, 255)
                area_center (Bright, Area, Row, Column)
                write_tuple ([Width, Height, Area, Column], 'xl-result.tup')
                """
        });
        string versionId = Get(saved, "id");

        var started = await client.Tool("halcon_run_script", new
        {
            sessionId = sid,
            scriptVersionId = versionId,
            inputs = new[] { new { name = "source", kind = "image", id = hugeImageId } },
            outputs = new[] { new Output("xl-result.tup", "tuple") }
        });
        var run = await client.WaitForRun(sid, Get(started, "id"));
        Assert.True(run.Result.State == "completed", run.Result.Message);
        Assert.Equal("xl", run.Input.Variant);
        var values = ((JsonElement)run.Result.Data!).GetProperty("xl-result.tup");
        Assert.Equal(34000, values[0].GetDouble());
        Assert.Equal(32, values[1].GetDouble());
        Assert.Equal(1600, values[2].GetDouble());
        Assert.InRange(values[3].GetDouble(), 33540, 33560);

        // 4. Fixed-script parameter tuning inherits variant="xl"
        var tunedStarted = await client.Tool("halcon_tune_parameters", new
        {
            sessionId = sid,
            baseRunId = run.Id,
            parameters = new { min_gray = 200 }
        });
        Assert.Equal("xl", Get(tunedStarted, "variant"));
        var tunedRun = await client.WaitForRun(sid, Get(tunedStarted, "id"));
        Assert.True(tunedRun.Result.State == "completed", tunedRun.Result.Message);
        Assert.Equal("xl", tunedRun.Input.Variant);

        // 5. Runtime auto-fallback: small input image, script generates >32768 px image internally under variant="auto"
        var overflowSaved = await client.Tool("halcon_save_script", new
        {
            sessionId = sid,
            engine = "hdev",
            name = "xl_runtime_overflow.hdev",
            sourceFormat = "body",
            script = """
                gen_image_const (Huge, 'byte', 34000, 16)
                get_image_size (Huge, Width, Height)
                write_tuple ([Width, Height], 'overflow-size.tup')
                """
        });
        var overflowStarted = await client.Tool("halcon_run_script", new
        {
            sessionId = sid,
            scriptVersionId = Get(overflowSaved, "id"),
            outputs = new[] { new Output("overflow-size.tup", "tuple") }
        });
        var overflowRun = await client.WaitForRun(sid, Get(overflowStarted, "id"));
        Assert.True(overflowRun.Result.State == "completed", overflowRun.Result.Message);
        Assert.Equal("xl", overflowRun.Input.Variant);
        var overflowValues = ((JsonElement)overflowRun.Result.Data!).GetProperty("overflow-size.tup");
        Assert.Equal(34000, overflowValues[0].GetDouble());
        Assert.Equal(16, overflowValues[1].GetDouble());

        // 6. Explicit variant="xl" works on normal-size image too
        string normalImageId = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = Image, preview = false }), "id");
        var explicitXlStarted = await client.Tool("halcon_run_script", new
        {
            sessionId = sid,
            scriptVersionId = versionId,
            variant = "xl",
            inputs = new[] { new { name = "source", kind = "image", id = normalImageId } },
            outputs = new[] { new Output("xl-result.tup", "tuple") }
        });
        var explicitXlRun = await client.WaitForRun(sid, Get(explicitXlStarted, "id"));
        Assert.True(explicitXlRun.Result.State == "completed", explicitXlRun.Result.Message);
        Assert.Equal("xl", explicitXlRun.Input.Variant);

        // 7. HScript + XL returns a clear diagnostic explaining MVTec 26.11 HDevelop-only XL support
        string sidHscript = Get(await client.Tool("halcon_create_session", new { name = "HScript XL guard" }), "id");
        var hscriptSaved = await client.Tool("halcon_save_script", new
        {
            sessionId = sidHscript,
            engine = "hscript",
            name = "guard.hscript",
            userFormatStatement = "Use hscript",
            script = "write_tuple (1, 'out.tup')"
        });
        Assert.Equal("xl_hscript_unsupported", await client.Error("halcon_run_script", new
        {
            sessionId = sidHscript,
            scriptVersionId = Get(hscriptSaved, "id"),
            variant = "xl",
            outputs = new[] { new Output("out.tup", "tuple") }
        }));

        Contract.Write(Path.Combine(Evidence, "v3-xl.json"), new
        {
            hugeImportAutoXl = true,
            hugeExecutionAutoXl = true,
            tunedInheritsXl = true,
            runtimeOverflowAutoXl = true,
            explicitXl = true,
            hscriptXlDiagnostic = true
        });
    }

    static void WriteGrayscalePng(string path, int width, int height, Func<int, int, byte> pixel)
    {
        using var output = File.Create(path);
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 0; // grayscale
        WritePngChunk(output, "IHDR", ihdr);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[width + 1];
            for (int y = 0; y < height; y++)
            {
                row[0] = 0; // filter None
                for (int x = 0; x < width; x++)
                    row[x + 1] = pixel(x, y);
                zlib.Write(row);
            }
        }
        WritePngChunk(output, "IDAT", compressed.ToArray());
        WritePngChunk(output, "IEND", []);
    }

    static void WritePngChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);
        uint crc = Crc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    static uint Crc32(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte[] buf in new[] { a, b })
            foreach (byte v in buf)
            {
                crc ^= v;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        return ~crc;
    }
}
