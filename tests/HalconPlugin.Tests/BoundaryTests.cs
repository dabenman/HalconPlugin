using System.Net;
using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task LargeHighBitDepthInputAndFailureStates()
    {
        await using var client = Open("boundary");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Input fidelity" }), "id");
        string other = Get(await client.Tool("halcon_create_session", new { name = "Other session" }), "id");
        string imagePath = Path.Combine(Evidence, "wide-uint16.tiff");
        SaveTiff(imagePath, 5001, 16);
        string originalHash = Contract.Hash(imagePath);
        var image = await client.Tool("halcon_import_image", new { sessionId, path = imagePath });
        Assert.Equal(5001, image.GetProperty("width").GetInt32());
        Assert.Equal("uint2", Get(image, "pixel_type"));
        Assert.Equal(originalHash, Get(image, "sha256"));
        Assert.Equal(originalHash, Contract.Hash(imagePath));
        string imageId = Get(image, "id");

        var smoke = await client.Tool("halcon_get_template", new { name = "stats", engine = "hscript" });
        string stats = Get(smoke, "script");
        var output = new[] { new { name = "image-info.tup", type = "tuple" } };
        Assert.Equal("not_found", await client.Error("halcon_start_run", new
        {
            sessionId = other, engine = "hscript", kind = "script", imageId, script = stats, outputs = output
        }));
        Assert.Equal("source_unavailable", await client.Error("halcon_import_image", new
        {
            sessionId, path = Path.Combine(Evidence, "file-that-does-not-exist.png")
        }));
        var s = await client.Tool("halcon_start_run", new
        {
            sessionId, engine = "hscript", kind = "script", imageId, script = stats, outputs = output
        });
        var status = (await client.WaitForRun(sessionId, Get(s, "run_id"))).Result;
        Assert.Equal("completed", status.State);
        var tuple = ((JsonElement)status.Data!).GetProperty("image-info.tup");
        Assert.Equal(5001, tuple[0].GetInt32());
        Assert.Equal("uint2", tuple[2].GetString());

        string slow = "wait_seconds (20)\n";
        var time = await client.Tool("halcon_start_run", new
        {
            sessionId, engine = "hscript", kind = "script", script = slow, timeoutSeconds = 1
        });
        var ended = await client.WaitForRun(sessionId, Get(time, "run_id"));
        Assert.Equal("timed_out", ended.Result.State);
        Assert.True(DateTimeOffset.UtcNow - ended.Created < TimeSpan.FromSeconds(6));

        var cancellation = await client.Tool("halcon_start_run", new
        {
            sessionId, engine = "hscript", kind = "script", script = slow
        });
        string runId = Get(cancellation, "run_id");
        Assert.Equal("not_found", await client.Error("halcon_get_run", new { sessionId = other, runId }));
        await client.Tool("halcon_cancel_run", new { sessionId, runId });
        Assert.Equal("cancelled", (await client.WaitForRun(sessionId, runId)).Result.State);
        Assert.Equal("forbidden", await client.Error("halcon_ui_action", new
        {
            viewToken = "bogus", action = "session", payload = new { }
        }));
        string url = Get(await client.Tool("halcon_open_workbench", new { sessionId }), "browser_url");
        using var http = new HttpClient();
        using var wrongOrigin = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(url), $"/api/preview/{imageId}"));
        wrongOrigin.Headers.TryAddWithoutValidation("Origin", "https://an.invalid");
        wrongOrigin.Headers.Add("X-Halcon-View", new Uri(url).Fragment[1..]);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(wrongOrigin)).StatusCode);
        Contract.Write(Path.Combine(Evidence, "fidelity-and-isolation.json"), new
        {
            width = 5001, pixelType = "uint2", originalHash, workerTimeout = ended.Result.State,
            cancellation = "cancelled", crossSession = "rejected", crossOrigin = "rejected"
        });
    }

    static void SaveTiff(string filename, int width, int height)
    {
        using var writer = new BinaryWriter(File.Create(filename));
        writer.Write((ushort)0x4949);
        writer.Write((ushort)42);
        writer.Write(8u);
        (ushort Id, ushort Type, uint Value)[] fields =
        [
            (256, 4, (uint)width), (257, 4, (uint)height), (258, 3, 16), (259, 3, 1), (262, 3, 1),
            (273, 4, 146), (277, 3, 1), (278, 4, (uint)height), (279, 4, (uint)(width * height * 2)),
            (284, 3, 1), (339, 3, 1)
        ];
        writer.Write((ushort)fields.Length);
        foreach (var field in fields)
        {
            writer.Write(field.Id);
            writer.Write(field.Type);
            writer.Write(1u);
            writer.Write(field.Value);
        }
        writer.Write(0u);
        for (int i = 0; i < width * height; i++)
            writer.Write((ushort)(i % 48000 + 1000));
    }

    [Fact]
    public async Task LookupFindsVersionedOperatorsAndProcedures()
    {
        await using var client = Open("knowledge");
        await client.Start();
        var guide = await client.Tool("halcon_read_knowledge", new { id = "halcon-development" });
        Assert.Contains("halcon_get_environment", Get(guide, "content"));
        Assert.Contains("source_unavailable", Get(guide, "content"));
        Assert.Contains("delivery_state", Get(guide, "content"));
        var queries = new (string Query, string Source)[]
        {
            ("read_image", "/read_image.html"), ("get_image_size", "/get_image_size.html"),
            ("get_image_type", "/get_image_type.html"), ("count_channels", "/count_channels.html"),
            ("gen_rectangle1", "/gen_rectangle1.html"), ("gen_rectangle2", "/gen_rectangle2.html"),
            ("threshold", "/threshold.html"), ("reduce_domain", "/reduce_domain.html"),
            ("create_shape_model", "/create_shape_model.html"), ("find_shape_model", "/find_shape_model.html"),
            ("get_shape_model_contours", "/get_shape_model_contours.html"), ("affine_trans_contour_xld", "/affine_trans_contour_xld.html"),
            ("write_shape_model", "/write_shape_model.html"), ("read_shape_model", "/read_shape_model.html"),
            ("write_tuple", "/write_tuple.html"), ("read_tuple", "/read_tuple.html"),
            ("clip.hdev", "/clip.hdev#main"), ("union_straight_contours_xld.hscript", "/union_straight_contours_xld.hscript"),
            ("fin_detection.hdev", "/fin_detection.hdev#main"), ("use_vector_variables.hdev", "/use_vector_variables.hdev#main")
        };
        int hits = 0;
        var misses = new List<string>();
        foreach (var (query, source) in queries)
        {
            var result = await client.Tool("halcon_search_knowledge", new { query, limit = 5 });
            var match = result.GetProperty("matches").EnumerateArray().FirstOrDefault(x => Get(x, "location").EndsWith(source));
            if (match.ValueKind == JsonValueKind.Undefined)
            {
                misses.Add(query);
                Assert.Contains('.', query);
                continue;
            }
            hits++;
            Assert.Equal("26.11.1.0", Get(match, "version"));
            Assert.Equal(64, Get(match, "sha256").Length);
            var sourceText = await client.Tool("halcon_read_knowledge", new { id = Get(match, "id"), count = 5 });
            Assert.False(string.IsNullOrWhiteSpace(Get(sourceText, "content")));
        }
        Assert.True(hits >= 18, "Misses: " + string.Join(", ", misses));
        Contract.Write(Path.Combine(Evidence, "knowledge.json"), new { total = queries.Length, hits, misses });
    }
}

