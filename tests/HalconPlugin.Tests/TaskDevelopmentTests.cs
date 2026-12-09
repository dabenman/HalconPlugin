using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    static string NativeSource(string engine, string body) => engine == "hscript" ? body :
        new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement("hdevelop", new XAttribute("file_version", "1.2"), new XAttribute("halcon_version", "26.11.1.0"),
                new XElement("procedure", new XAttribute("name", "main"), new XElement("interface"),
                    new XElement("body", body.Trim().Split('\n').Select(line => new XElement("l", line.TrimEnd('\r')))),
                    new XElement("docu", new XAttribute("id", "main"), new XElement("parameters"))))).ToString();

    [Fact]
    public async Task MultiImageMeasurementDeliversNativeFilesAndReplays()
    {
        var client = Open("v2-measurement");
        var exports = new List<string>();
        string sessionId = "";
        try
        {
            await client.Start();
            sessionId = Get(await client.Tool("halcon_create_session", new { name = "Clip measurements" }), "id");
            string source = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
            AssertChatPngs(await client.Call("halcon_view_image", new { sessionId, imageId = source }));
            string reference = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
            var notes = await client.Tool("halcon_remember_task", new
            {
                sessionId, summary = "Segment clips, measure bounding dimensions and classify foreground area.",
                facts = new[] { "Threshold 95", "Foreground component area 5000–10000", "Accept area at least 6000 pixels" },
                openQuestions = Array.Empty<string>()
            });
            Assert.Equal(1, notes.GetProperty("revision").GetInt32());
            Assert.Equal("stale_revision", await client.Error("halcon_remember_task", new
            {
                sessionId, summary = "Old context", facts = Array.Empty<string>(), openQuestions = Array.Empty<string>(), revision = 0
            }));

            const string body = """
                read_tuple ('input-source.tup', SourceFile)
                read_tuple ('input-reference.tup', ReferenceFile)
                read_image (Image, SourceFile)
                read_image (Reference, ReferenceFile)
                abs_diff_image (Image, Reference, Difference, 1)
                min_max_gray (Difference, Difference, 0, Min, Max, Range)
                read_dict ('parameters.json', [], [], Parameters)
                get_dict_tuple (Parameters, 'threshold', Threshold)
                get_dict_tuple (Parameters, 'min_area', MinArea)
                get_dict_tuple (Parameters, 'max_area', MaxArea)
                get_dict_tuple (Parameters, 'accept_area', AcceptArea)
                threshold (Image, Foreground, 0, Threshold - 1)
                connection (Foreground, Components)
                select_shape (Components, Clips, 'area', 'and', MinArea, MaxArea)
                area_center (Clips, Areas, Rows, Columns)
                smallest_rectangle1 (Clips, Top, Left, Bottom, Right)
                Widths := Right - Left + 1
                Heights := Bottom - Top + 1
                tuple_greater_equal_elem (Areas, AcceptArea, Accepted)
                count_obj (Clips, Count)
                write_tuple ([Count, sum(Accepted), sum(Areas), Max, 'measured'], 'summary.tup')
                write_tuple (Areas, 'areas.tup')
                write_tuple (Rows, 'rows.tup')
                write_tuple (Columns, 'columns.tup')
                write_tuple (Widths, 'widths.tup')
                write_tuple (Heights, 'heights.tup')
                write_object (Clips, 'clips.hobj')
                write_image (Image, 'tiff', 0, 'processed.tiff')
                """;
            var expected = Contract.Read<MeasurementFixture>(Path.Combine(Root, "tests/fixtures/clip-measurement.json"));
            foreach (string engine in new[] { "hscript", "hdev" })
            {
                string script = NativeSource(engine, body);
                var saved = await client.Tool("halcon_save_script", new
                {
                    sessionId, engine, name = "measure_clips." + engine, script, userFormatStatement = "Use " + engine,
                    dependencies = new[] { new { name = "method.txt", text = "MVTec clip example threshold/connection/area filtering, followed by bounding-box measurements." } }
                });
                string version = Get(saved, "id");
                Assert.Equal("delivery_dependency_missing", await client.Error("halcon_deliver_script", new { sessionId, scriptVersionId = version }));
                var preparation = await client.Tool("halcon_prepare_script", new { sessionId, scriptVersionId = version,
                    inputs = new[] { new { name = "source", kind = "image", id = source }, new { name = "reference", kind = "image", id = reference } },
                    parameters = new { threshold = 95, min_area = 5000, max_area = 10000, accept_area = 6000 }, outputs = Array.Empty<Output>() });
                var prepared = await client.WaitForRun(sessionId, Get(preparation, "id"));
                Assert.Equal("not_executed", prepared.Result.State);
                var unexecuted = await client.Call("halcon_deliver_script", new { sessionId, runId = prepared.Id });
                Assert.Equal("not_executed", Get(unexecuted.GetProperty("structuredContent"), "execution_state"));
                Assert.Contains(unexecuted.GetProperty("content").EnumerateArray(), content => Get(content, "type") == "resource_link");
                var draftFile = unexecuted.GetProperty("structuredContent").GetProperty("files")[0];
                Assert.Equal(script, await File.ReadAllTextAsync(Get(draftFile, "path")));
                var outputs = new[]
                {
                    new { name = "summary.tup", type = "tuple", overlayOn = (string?)null },
                    new { name = "areas.tup", type = "series", overlayOn = (string?)null },
                    new { name = "rows.tup", type = "tuple", overlayOn = (string?)null },
                    new { name = "columns.tup", type = "tuple", overlayOn = (string?)null },
                    new { name = "widths.tup", type = "tuple", overlayOn = (string?)null },
                    new { name = "heights.tup", type = "tuple", overlayOn = (string?)null },
                    new { name = "clips.hobj", type = "region", overlayOn = (string?)"source" },
                    new { name = "processed.tiff", type = "image", overlayOn = (string?)null }
                };
                var started = await client.Tool("halcon_run_script", new
                {
                    sessionId, scriptVersionId = version,
                    inputs = new[] { new { name = "source", kind = "image", id = source },
                        new { name = "reference", kind = "image", id = reference } },
                    parameters = new { threshold = 95, min_area = 5000, max_area = 10000, accept_area = 6000 }, outputs
                });
                string runId = Get(started, "id");
                var run = await client.WaitForRun(sessionId, runId);
                Assert.True(run.Result.State == "completed", run.Result.Message);
                Assert.Equal(version, run.Input.ScriptVersionId);
                Assert.Equal(2, run.Input.Inputs!.Length);
                AssertMeasurement(run.Result, expected);
                var presented = await client.Call("halcon_present_result", new { sessionId, runId });
                Assert.Equal(3, presented.GetProperty("content").EnumerateArray().Count(p => Get(p, "type") == "image"));
                AssertChatPngs(presented);
                var delivery = await client.Tool("halcon_deliver_script", new { sessionId, runId });
                Assert.Equal("completed", Get(delivery, "execution_state"));
                Assert.Contains(delivery.GetProperty("files").EnumerateArray(), f => Get(f, "name") == "method.txt");
                string zip = Get(await client.Tool("halcon_export_project", new { sessionId, runId }), "path");
                string copied = Path.Combine(Evidence, "measure-clips-" + engine + ".zip");
                File.Copy(zip, copied, overwrite: true);
                exports.Add(copied);
                foreach (var file in delivery.GetProperty("files").EnumerateArray())
                    if (Get(file, "name").EndsWith("." + engine, StringComparison.Ordinal))
                        File.Copy(Get(file, "path"), Path.Combine(Evidence, "measure_clips." + engine), overwrite: true);

                string nextScript = NativeSource(engine, """
                    read_tuple ('input-previous.tup', File)
                    read_tuple (File, Measurements)
                    write_tuple ([Measurements[0], Measurements[1]], 'reused.tup')
                    """);
                var next = await client.Tool("halcon_save_script", new { sessionId, engine, name = "review." + engine, script = nextScript });
                var follow = await client.Tool("halcon_run_script", new
                {
                    sessionId, scriptVersionId = Get(next, "id"),
                    inputs = new[] { new { name = "previous", kind = "artifact", id = "summary.tup", runId } },
                    outputs = new[] { new { name = "reused.tup", type = "tuple" } }
                });
                var reused = await client.WaitForRun(sessionId, Get(follow, "id"));
                Assert.True(reused.Result.State == "completed", reused.Result.Message);
                Assert.Equal(13, ((JsonElement)reused.Result.Data!).GetProperty("reused.tup")[0].GetInt32());
                await client.Tool("halcon_record_feedback", new { sessionId, runId, artifact = "clips.hobj",
                    note = "Use these measured components for the next revision.", itemId = "component-1" });
            }
            await client.Tool("halcon_clean_workspace", new { sessionId });
            Assert.Equal("session_closed", await client.Error("halcon_get_task", new { sessionId }));
        }
        finally { await client.DisposeAsync(); }

        var fixture = Contract.Read<MeasurementFixture>(Path.Combine(Root, "tests/fixtures/clip-measurement.json"));
        foreach (string zip in exports)
        {
            string directory = Path.Combine(Evidence, "v2-replay-" + Path.GetFileNameWithoutExtension(zip) + "-" + Contract.Id());
            System.IO.Compression.ZipFile.ExtractToDirectory(zip, directory);
            AssertMeasurement(await RunStandalone(directory), fixture);
        }
        Assert.True(File.Exists(Path.Combine(Evidence, "measure_clips.hscript")));
        Contract.Write(Path.Combine(Evidence, "v2-measurement.json"), new
        {
            engines = new[] { "hscript", "hdev" }, multipleImages = true, components = 13,
            accepted = 9, foregroundArea = 82532, standaloneReplay = true, fileDelivery = true, cleanup = true
        });
    }

    sealed record MeasurementFixture(int Count, int Accepted, int TotalArea, MeasuredComponent[] Components);
    static void AssertChatPngs(JsonElement result)
    {
        var images = result.GetProperty("content").EnumerateArray().Where(c => Get(c, "type") == "image").ToArray();
        Assert.NotEmpty(images);
        foreach (var image in images)
        {
            var bytes = Convert.FromBase64String(Get(image, "data"));
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, bytes.Take(8));
        }
    }
    sealed record MeasuredComponent(int Area, double Row, double Column, int Width, int Height);

    static void AssertMeasurement(JobResult result, MeasurementFixture expected)
    {
        Assert.True(result.State == "completed", result.Message);
        var data = (JsonElement)result.Data!;
        var summary = data.GetProperty("summary.tup");
        Assert.Equal(expected.Count, summary[0].GetInt32());
        Assert.Equal(expected.Accepted, summary[1].GetInt32());
        Assert.Equal(expected.TotalArea, summary[2].GetInt32());
        Assert.Equal(0, summary[3].GetInt32());
        Assert.Equal("measured", summary[4].GetString());
        var areas = data.GetProperty("areas.tup");
        var rows = data.GetProperty("rows.tup");
        var columns = data.GetProperty("columns.tup");
        for (int i = 0; i < areas.GetArrayLength(); i++)
        {
            var reference = expected.Components.MinBy(p => Math.Abs(p.Row - rows[i].GetDouble()) + Math.Abs(p.Column - columns[i].GetDouble()))!;
            Assert.Equal(reference.Area, areas[i].GetInt32());
            Assert.Equal(reference.Width, data.GetProperty("widths.tup")[i].GetInt32());
            Assert.Equal(reference.Height, data.GetProperty("heights.tup")[i].GetInt32());
        }
    }

    [Fact]
    public async Task CodexUsesItsQuestionCardAndPersistsTheExplicitFormat()
    {
        await using var client = Open("codex-format-choice");
        await client.Start("codex-mcp-client", advertiseForm: true);
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Format choice" }), "id");
        var question = await client.Tool("halcon_choose_script_format", new { sessionId });
        Assert.Equal("ask_in_chat", Get(question, "state"));
        Assert.Equal("request_user_input_async", Get(question, "preferred_channel"));
        Assert.Equal(new[] { "HDevelop（.hdev）", "HScript（.hscript）" },
            question.GetProperty("choices").EnumerateArray().Select(answer => answer.GetString()));
        var before = await client.Tool("halcon_get_task", new { sessionId });
        Assert.Equal(JsonValueKind.Null, before.GetProperty("script_format").ValueKind);
        Assert.Equal("script_format_required", await client.Error("halcon_choose_script_format", new { sessionId, engine = "hdev" }));
        var selected = await client.Tool("halcon_choose_script_format", new
        {
            sessionId, engine = "hdev", userFormatStatement = "HDevelop（.hdev）"
        });
        Assert.Equal("hdev", Get(selected, "engine"));
        var repeated = await client.Tool("halcon_choose_script_format", new { sessionId });
        Assert.Equal("HDevelop（.hdev）", Get(repeated, "user_statement"));
        var script = await client.Tool("halcon_save_script", new
        {
            sessionId, engine = "hdev", name = "chosen.hdev", sourceFormat = "body",
            script = "write_tuple (1, 'value.tup')"
        });
        Assert.Equal("hdev", Get(script, "engine"));
    }

    [Fact]
    public async Task GenericSelectionsSnapshotAndLanguageQuestions()
    {
        await using var client = Open("v2-selections");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "General selections" }), "id");
        string imageId = Get(await client.Tool("halcon_import_image", new { sessionId, path = Image }), "id");
        var asked = await client.Tool("halcon_ask_question", new { question = "這次輸出哪種腳本？", choices = new[] { "HScript", "HDevelop" } });
        Assert.Equal("ask_in_chat", Get(asked, "state"));
        var open = await client.Call("halcon_request_interaction", new
        {
            sessionId, question = "請指出量測點與線及處理範圍", imageIds = new[] { imageId }
        });
        string viewToken = Get(open.GetProperty("_meta"), "view_token");
        var interaction = open.GetProperty("structuredContent").GetProperty("interaction");
        var shapes = new[]
        {
            new Geometry(100, 100, Shape: "point"),
            new Geometry(Shape: "line", Points: [new(100, 150), new(160, 220)]),
            new Geometry(Shape: "polygon", Points: [new(200, 200), new(200, 300), new(300, 300), new(270, 220)])
        };
        var saved = new List<Roi>();
        foreach (var geometry in shapes)
        {
            var selection = await client.Tool("halcon_ui_action", new { viewToken, action = "save_roi", payload = new
            {
                image_id = imageId, geometry = JsonSerializer.SerializeToElement(geometry, Contract.Json)
            } });
            saved.Add(selection.Deserialize<Roi>(Contract.Json)!);
        }
        Assert.Equal(new[] { "區域 A", "區域 B", "區域 C" }, saved.Select(r => r.Name));
        var completed = await client.Tool("halcon_ui_action", new { viewToken, action = "complete", payload = new
        {
            id = Get(interaction, "id"), revision = 1, submission_id = "user-submit",
            state = "completed", selections = saved.Select(r => new { id = r.Id, revision = r.Revision }), image_ids = new[] { imageId }
        } });
        Assert.Equal(3, completed.GetProperty("selection_snapshots").GetArrayLength());
        Assert.Equal("script_format_required", await client.Error("halcon_save_script", new
        {
            sessionId, engine = "hscript", name = "unconfirmed.hscript", script = "write_tuple (1, 'value.tup')"
        }));
        var language = await client.Tool("halcon_choose_script_format", new { sessionId });
        Assert.Equal("ask_in_chat", Get(language, "state"));
        var source = await client.Tool("halcon_save_script", new
        {
            sessionId, engine = "hscript", name = "selections.hscript", userFormatStatement = "Use HScript", script = """
                read_object (Point, 'binding-origin.hobj')
                read_object (Line, 'binding-axis.hobj')
                read_object (Area, 'binding-measure.hobj')
                area_center (Point, PointArea, R, C)
                area_center (Line, LineArea, R1, C1)
                area_center (Area, PolygonArea, R2, C2)
                write_tuple ([PointArea, LineArea, PolygonArea], 'selection-info.tup')
                """
        });
        var start = await client.Tool("halcon_run_script", new
        {
            sessionId, scriptVersionId = Get(source, "id"),
            selections = saved.Select((r, i) => new { name = new[] { "origin", "axis", "measure" }[i], selectionId = r.Id, revision = r.Revision }),
            outputs = new[] { new { name = "selection-info.tup", type = "tuple" } }
        });
        var run = await client.WaitForRun(sessionId, Get(start, "id"));
        Assert.True(run.Result.State == "completed", run.Result.Message);
        var tuple = ((JsonElement)run.Result.Data!).GetProperty("selection-info.tup");
        Assert.Equal(1, tuple[0].GetInt32());
        Assert.True(tuple[1].GetDouble() > 1);
        Assert.True(tuple[2].GetDouble() > 100);
        var delivery = await client.Tool("halcon_deliver_script", new { sessionId, runId = run.Id });
        Assert.Contains(delivery.GetProperty("files").EnumerateArray(), f => Get(f, "name") == "binding-origin.hobj");
    }

    [Theory]
    [InlineData("hdev")]
    [InlineData("hscript")]
    public async Task NativeProcedureIsDeliveredWithItsCaller(string engine)
    {
        await using var client = Open("v2-procedure");
        await client.Start();
        string sessionId = Get(await client.Tool("halcon_create_session", new { name = "Dependent native procedures" }), "id");
        const string procedure = """
            <hdevelop file_version="1.2" halcon_version="26.11.1.0">
              <procedure name="width_from_bounds">
                <interface><ic><par name="Left" base_type="ctrl" dimension="0"/><par name="Right" base_type="ctrl" dimension="0"/></ic><oc><par name="Width" base_type="ctrl" dimension="0"/></oc></interface>
                <body><l>Width := Right - Left + 1</l></body>
                <docu id="width_from_bounds"><parameters><parameter id="Left"/><parameter id="Right"/><parameter id="Width"/></parameters></docu>
              </procedure>
            </hdevelop>
            """;
        string dependency = engine == "hdev" ? procedure : """
            public proc width_from_bounds (tuple Left, tuple Right, out tuple Width)
                Width := Right - Left + 1
            endproc
            """;
        string body = "width_from_bounds (10, 20, Width)\nwrite_tuple (Width, 'width.tup')";
        if (engine == "hscript")
            body = "from './width_from_bounds' import *\n" + body;
        var saved = await client.Tool("halcon_save_script", new
        {
            sessionId, engine, name = "use_procedure." + engine, userFormatStatement = "Use " + engine,
            script = NativeSource(engine, body),
            dependencies = new[] { new { name = "width_from_bounds." + (engine == "hdev" ? "hdvp" : "hscript"), text = dependency } }
        });
        var start = await client.Tool("halcon_run_script", new
        {
            sessionId, scriptVersionId = Get(saved, "id"), outputs = new[] { new { name = "width.tup", type = "tuple" } }
        });
        var run = await client.WaitForRun(sessionId, Get(start, "id"));
        Assert.True(run.Result.State == "completed", run.Result.Message);
        Assert.Equal(11, ((JsonElement)run.Result.Data!).GetProperty("width.tup")[0].GetInt32());
        var delivery = await client.Tool("halcon_deliver_script", new { sessionId, runId = run.Id });
        Assert.Contains(delivery.GetProperty("files").EnumerateArray(), file => Get(file, "name") ==
            "width_from_bounds." + (engine == "hdev" ? "hdvp" : "hscript"));
        var zip = await client.Tool("halcon_export_project", new { sessionId, runId = run.Id });
        string folder = Path.Combine(Evidence, "procedure-replay-" + Contract.Id());
        System.IO.Compression.ZipFile.ExtractToDirectory(Get(zip, "path"), folder);
        var replay = await RunStandalone(folder);
        Assert.Equal(11, ((JsonElement)replay.Data!).GetProperty("width.tup")[0].GetInt32());
    }
}
