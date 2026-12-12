using System.IO.Compression;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task CropPatchReturnsNative1To1PixelsGrayStatsAndSupportsDeepZoomEndpoint()
    {
        var client = Open("v3-p0-crop");
        string tempImg = Path.Combine(Path.GetTempPath(), $"halcon-p0-crop-{Guid.NewGuid():N}.png");
        try
        {
            // Create a 2000x2000 PNG (>1600 preview max) with a bright 24x24 defect at (1000..1023, 1000..1023)
            WriteTestPng(tempImg, 2000, 2000, (r, c) =>
                (r >= 1000 && r < 1024 && c >= 1000 && c < 1024) ? (byte)255 : (byte)30);

            await client.Start();
            string sid = Get(await client.Tool("halcon_create_session", new { name = "P0 Crop Patch" }), "id");
            var imported = await client.Tool("halcon_import_image", new { sessionId = sid, path = tempImg, preview = true });
            string imageId = Get(imported, "id");
            Assert.Equal(2000, imported.GetProperty("width").GetInt32());
            Assert.Equal(1600, imported.GetProperty("preview_width").GetInt32());

            // Call halcon_crop_patch around the 24x24 bright defect at 1:1 native resolution
            var crop = await client.Tool("halcon_crop_patch", new
            {
                sessionId = sid,
                imageId,
                row1 = 980,
                column1 = 980,
                row2 = 1043,
                column2 = 1043,
                maxSide = 1600
            });
            Assert.Equal(64, crop.GetProperty("output_width").GetInt32());
            Assert.Equal(64, crop.GetProperty("output_height").GetInt32());
            Assert.Equal(1.0, crop.GetProperty("scale").GetDouble(), 3);
            Assert.Equal(30.0, crop.GetProperty("min_gray").GetDouble(), 1);
            Assert.Equal(255.0, crop.GetProperty("max_gray").GetDouble(), 1);
            Assert.True(crop.GetProperty("mean_gray").GetDouble() > 50.0);

            // Verify browser Deep-Zoom /api/crop/{image} endpoint returns PNG + X-Halcon-Crop-Rect
            var opened = await client.Tool("halcon_open_workbench", new { sessionId = sid });
            string browserUrl = Get(opened, "browser_url");
            var uri = new Uri(browserUrl);
            string token = uri.Fragment.TrimStart('#');
            using var http = new HttpClient();
            using var req = new HttpRequestMessage(HttpMethod.Get,
                $"{uri.GetLeftPart(UriPartial.Authority)}/api/crop/{imageId}?row1=980&col1=980&row2=1043&col2=1043&maxSide=1400");
            req.Headers.Add("X-Halcon-View", token);
            using var resp = await http.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            Assert.Equal("image/png", resp.Content.Headers.ContentType?.MediaType);
            Assert.True(resp.Headers.TryGetValues("X-Halcon-Crop-Rect", out var rects));
            Assert.Equal("980,980,1043,1043", rects.First());
            byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
            Assert.True(bytes.Length > 100);

            // Verify /api/pixel/{image} returns exact native 1-channel pixel values
            using var pxReq = new HttpRequestMessage(HttpMethod.Get,
                $"{uri.GetLeftPart(UriPartial.Authority)}/api/pixel/{imageId}?row=1010&col=1010&radius=4");
            pxReq.Headers.Add("X-Halcon-View", token);
            using var pxResp = await http.SendAsync(pxReq);
            pxResp.EnsureSuccessStatusCode();
            var pxJson = await JsonDocument.ParseAsync(await pxResp.Content.ReadAsStreamAsync());
            var pxRoot = pxJson.RootElement;
            Assert.Equal(1, pxRoot.GetProperty("channels").GetInt32());
            Assert.Equal(9, pxRoot.GetProperty("width").GetInt32());
            Assert.Equal(9, pxRoot.GetProperty("height").GetInt32());
            int centerIdx = 4 * 9 + 4;
            Assert.Equal(255.0, pxRoot.GetProperty("values")[0][centerIdx].GetDouble(), 1);

            // Also verify 3-channel RGB native pixel values via /api/pixel/{image}
            string tempRgb = Path.Combine(Path.GetTempPath(), $"halcon-p0-rgb-{Guid.NewGuid():N}.png");
            try
            {
                WriteTestRgbPng(tempRgb, 64, 64, (r, c) =>
                    (r == 20 && c == 30) ? ((byte)12, (byte)134, (byte)245) : ((byte)10, (byte)20, (byte)30));
                string rgbId = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = tempRgb, preview = false }), "id");
                using var rgbReq = new HttpRequestMessage(HttpMethod.Get,
                    $"{uri.GetLeftPart(UriPartial.Authority)}/api/pixel/{rgbId}?row=20&col=30&radius=2");
                rgbReq.Headers.Add("X-Halcon-View", token);
                using var rgbResp = await http.SendAsync(rgbReq);
                rgbResp.EnsureSuccessStatusCode();
                var rgbJson = await JsonDocument.ParseAsync(await rgbResp.Content.ReadAsStreamAsync());
                var vals = rgbJson.RootElement.GetProperty("values");
                Assert.Equal(3, rgbJson.RootElement.GetProperty("channels").GetInt32());
                int rgbCenter = 2 * 5 + 2;
                Assert.Equal(12.0, vals[0][rgbCenter].GetDouble(), 1);
                Assert.Equal(134.0, vals[1][rgbCenter].GetDouble(), 1);
                Assert.Equal(245.0, vals[2][rgbCenter].GetDouble(), 1);
            }
            finally { try { if (File.Exists(tempRgb)) File.Delete(tempRgb); } catch { } }

            // Drive Workbench in Playwright to verify pixel-exact rendering, visible #hdTile, #pixelGrid, and G 255 readout
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
            var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 820 } });
            await page.GotoAsync(browserUrl);
            await page.WaitForSelectorAsync("#empty", new() { State = WaitForSelectorState.Hidden });
            await page.WaitForFunctionAsync("() => document.querySelector('#pixels')?.getAttribute('href')?.length > 0");

            string imgRenderPixels = await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('#pixels')).imageRendering");
            string imgRenderHd = await page.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('#hdTile')).imageRendering");
            Assert.Equal("pixelated", imgRenderPixels);
            Assert.Equal("pixelated", imgRenderHd);

            // Zoom to 1600% (16x) centered on (1000, 1000) -> #hdTile becomes display !== 'none' with href, #pixelGrid renders lines
            await page.SelectOptionAsync("#zoom", "16");
            await page.WaitForFunctionAsync(@"() => {
                const tile = document.querySelector('#hdTile');
                const badge = document.querySelector('#hdBadge');
                return tile && getComputedStyle(tile).display !== 'none' && !!tile.getAttribute('href') &&
                       badge && !badge.hidden && badge.textContent === 'HD 1:1';
            }");
            int gridLines = await page.EvaluateAsync<int>("() => document.querySelectorAll('#pixelGrid line').length");
            Assert.True(gridLines > 10, $"Expected pixel grid lines at 1600% zoom, got {gridLines}");

            // Move pointer over center defect region (1000..1023, 1000..1023) -> #pointer shows G 255
            var sceneBox = await page.Locator("#scene").BoundingBoxAsync();
            Assert.NotNull(sceneBox);
            await page.Mouse.MoveAsync(sceneBox!.X + sceneBox.Width / 2f + 16f, sceneBox.Y + sceneBox.Height / 2f + 16f);
            await page.WaitForFunctionAsync("() => /\\bG 255\\b/.test(document.querySelector('#pointer')?.textContent || '')");
        }
        finally
        {
            await client.DisposeAsync();
            try { if (File.Exists(tempImg)) File.Delete(tempImg); } catch { }
        }
    }

    [Fact]
    public async Task BatchEvaluationAndParameterSweepComputeConfusionMatrixAndFindRobustPlateau()
    {
        var client = Open("v3-p0-batch-sweep");
        var tempFiles = new List<string>();
        try
        {
            string MakeBlobImage(string tag, int blobSize)
            {
                string path = Path.Combine(Path.GetTempPath(), $"halcon-p0-{tag}-{Guid.NewGuid():N}.png");
                WriteTestPng(path, 128, 128, (r, c) =>
                    (r >= 40 && r < 40 + blobSize && c >= 40 && c < 40 + blobSize) ? (byte)240 : (byte)20);
                tempFiles.Add(path);
                return path;
            }

            // 2 OK images with tiny 4x4 noise (area=16), 2 NG images with real 12x12 defect (area=144)
            string ok1 = MakeBlobImage("ok1", 4);
            string ok2 = MakeBlobImage("ok2", 4);
            string ng1 = MakeBlobImage("ng1", 12);
            string ng2 = MakeBlobImage("ng2", 12);

            await client.Start();
            string sid = Get(await client.Tool("halcon_create_session", new { name = "P0 Batch & Sweep" }), "id");
            string ok1Id = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = ok1, preview = false }), "id");
            string ok2Id = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = ok2, preview = false }), "id");
            string ng1Id = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = ng1, preview = false }), "id");
            string ng2Id = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = ng2, preview = false }), "id");

            const string scriptBody = """
MinGray := 180
MinArea := 50.0
ParamFile := 'parameters.json'
file_exists (ParamFile, ParamExists)
if (ParamExists)
    try
        read_dict (ParamFile, 'convert_json_arrays_to', 'tuple_if_possible', ParamDict)
        get_dict_param (ParamDict, 'key_exists', 'min_area', HasMinArea)
        if (HasMinArea)
            get_dict_tuple (ParamDict, 'min_area', V)
            tuple_is_int (V, IsInt)
            tuple_is_real (V, IsReal)
            if (IsInt or IsReal)
                MinArea := V
            endif
        endif
    catch (Exception)
    endtry
endif
read_tuple ('image.tup', ImageFile)
read_image (Image, ImageFile)
threshold (Image, Bright, MinGray, 255)
connection (Bright, Connected)
select_shape (Connected, DefectRegions, 'area', 'and', MinArea, 999999)
count_obj (DefectRegions, DefectCount)
write_object (DefectRegions, 'defects.hobj')
write_tuple (DefectCount, 'defect-count.tup')
""";

            var saved = await client.Tool("halcon_save_script", new
            {
                sessionId = sid,
                engine = "hdev",
                name = "batch_defect.hdev",
                script = scriptBody,
                sourceFormat = "body",
                userFormatStatement = "Use HDevelop",
                defaultParameters = new { min_area = 5.0 }
            });
            string versionId = Get(saved, "id");

            var dataset = new[]
            {
                new { imageId = ok1Id, expected = "ok", label = "OK-1" },
                new { imageId = ok2Id, expected = "ok", label = "OK-2" },
                new { imageId = ng1Id, expected = "ng", label = "NG-1" },
                new { imageId = ng2Id, expected = "ng", label = "NG-2" }
            };
            var outputs = new[]
            {
                new Output("defects.hobj", "region", OverlayOn: "source"),
                new Output("defect-count.tup", "tuple")
            };

            // 1. Batch run with overly sensitive min_area=5 -> 2 TP, 2 FP (100% overkill)
            var batch = await client.Tool("halcon_run_batch", new
            {
                sessionId = sid,
                scriptVersionId = versionId,
                imageInputName = "source",
                items = dataset,
                outputs,
                metricOutput = "defects.hobj",
                ngThreshold = 1.0,
                ngDirection = "gte",
                parameters = new { min_area = 5.0 },
                maxParallelism = 2
            });
            Assert.Equal(4, batch.GetProperty("completed").GetInt32());
            Assert.Equal(0, batch.GetProperty("failed").GetInt32());
            var cm = batch.GetProperty("confusion_matrix");
            Assert.Equal(2, cm.GetProperty("tp").GetInt32());
            Assert.Equal(2, cm.GetProperty("fp").GetInt32());
            Assert.Equal(0, cm.GetProperty("tn").GetInt32());
            Assert.Equal(0, cm.GetProperty("fn").GetInt32());
            Assert.Equal(1.0, cm.GetProperty("overkill_rate").GetDouble(), 3);
            Assert.Equal(2, batch.GetProperty("worst_cases").GetArrayLength());

            // 2. Parameter sweep across min_area = [5, 50, 80, 250]
            var sweep = await client.Tool("halcon_sweep_parameters", new
            {
                sessionId = sid,
                scriptVersionId = versionId,
                imageInputName = "source",
                items = dataset,
                outputs,
                metricOutput = "defect-count.tup",
                axes = new[] { new { name = "min_area", values = new object[] { 5.0, 50.0, 80.0, 250.0 } } },
                ngThreshold = 1.0,
                ngDirection = "gte",
                maxParallelism = 2
            });
            Assert.Equal(4, sweep.GetProperty("total_combinations").GetInt32());
            var best = sweep.GetProperty("best");
            var bestCm = best.GetProperty("confusion_matrix");
            Assert.True(bestCm.GetProperty("tp").GetInt32() == 2 && bestCm.GetProperty("tn").GetInt32() == 2,
                "Unexpected sweep result: " + sweep.GetRawText());
            Assert.Equal(0, bestCm.GetProperty("fp").GetInt32());
            Assert.Equal(0, bestCm.GetProperty("fn").GetInt32());
            Assert.Equal(1.0, bestCm.GetProperty("accuracy").GetDouble(), 3);
            Assert.Equal(0.0, bestCm.GetProperty("overkill_rate").GetDouble(), 3);
            Assert.Equal(0.0, bestCm.GetProperty("escape_rate").GetDouble(), 3);
            Assert.True(best.GetProperty("robust_neighbors").GetInt32() >= 1);
            double bestArea = best.GetProperty("parameters").GetProperty("min_area").GetDouble();
            Assert.True(bestArea is 50.0 or 80.0, $"Expected plateau optimum 50 or 80, got {bestArea}");
        }
        finally
        {
            await client.DisposeAsync();
            foreach (var f in tempFiles)
                try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
    }

    static void WriteTestPng(string path, int width, int height, Func<int, int, byte> pixelAt)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] len = BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(data.Length));
            byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(len); s.Write(t); s.Write(data);
            uint crc = Crc32(t, data);
            s.Write(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(unchecked((int)crc))));
        }
        static uint Crc32(byte[] a, byte[] b)
        {
            uint crc = 0xFFFFFFFF;
            foreach (var arr in new[] { a, b })
                foreach (byte v in arr)
                {
                    crc ^= v;
                    for (int k = 0; k < 8; k++)
                        crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
                }
            return ~crc;
        }
        byte[] ihdr = new byte[13];
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(width)).CopyTo(ihdr, 0);
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(height)).CopyTo(ihdr, 4);
        ihdr[8] = 8; ihdr[9] = 0; // 8-bit grayscale
        WriteChunk(fs, "IHDR", ihdr);
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] rowBuf = new byte[1 + width];
            for (int r = 0; r < height; r++)
            {
                rowBuf[0] = 0;
                for (int c = 0; c < width; c++) rowBuf[1 + c] = pixelAt(r, c);
                zlib.Write(rowBuf, 0, rowBuf.Length);
            }
        }
        WriteChunk(fs, "IDAT", raw.ToArray());
        WriteChunk(fs, "IEND", []);
    }

    static void WriteTestRgbPng(string path, int width, int height, Func<int, int, (byte R, byte G, byte B)> pixelAt)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] len = BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(data.Length));
            byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(len); s.Write(t); s.Write(data);
            uint crc = Crc32(t, data);
            s.Write(BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(unchecked((int)crc))));
        }
        static uint Crc32(byte[] a, byte[] b)
        {
            uint crc = 0xFFFFFFFF;
            foreach (var arr in new[] { a, b })
                foreach (byte v in arr)
                {
                    crc ^= v;
                    for (int k = 0; k < 8; k++)
                        crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
                }
            return ~crc;
        }
        byte[] ihdr = new byte[13];
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(width)).CopyTo(ihdr, 0);
        BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(height)).CopyTo(ihdr, 4);
        ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
        WriteChunk(fs, "IHDR", ihdr);
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] rowBuf = new byte[1 + width * 3];
            for (int r = 0; r < height; r++)
            {
                rowBuf[0] = 0;
                for (int c = 0; c < width; c++)
                {
                    var (red, green, blue) = pixelAt(r, c);
                    int o = 1 + c * 3;
                    rowBuf[o] = red; rowBuf[o + 1] = green; rowBuf[o + 2] = blue;
                }
                zlib.Write(rowBuf, 0, rowBuf.Length);
            }
        }
        WriteChunk(fs, "IDAT", raw.ToArray());
        WriteChunk(fs, "IEND", []);
    }
}
