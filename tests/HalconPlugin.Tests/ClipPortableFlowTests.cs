using System.IO.Compression;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Theory]
    [InlineData("hdev")]
    [InlineData("hscript")]
    public async Task ClipUsesFormalToolsForRenderingEvaluationAndPortableDelivery(string engine)
    {
        var client = Open("v3-clip-" + engine);
        string zip, sid, runId;
        JsonElement evaluation;
        try
        {
            await client.Start();
            sid = Get(await client.Tool("halcon_create_session", new { name = "Clip 0.3 product regression" }), "id");
            string imageId = Get(await client.Tool("halcon_import_image", new { sessionId = sid, path = Image, preview = false }), "id");
            // Replay the user's previously confirmed Golden as a regression fixture.
            // This automated submission is not desktop human-interaction acceptance.
            var selection = await client.Tool("halcon_propose_roi", new { sessionId = sid,
                draft = new { imageId, name = "區域 A", geometry = Fixture().Golden } });
            var request = await client.Call("halcon_request_interaction", new { sessionId = sid,
                question = "確認已選取的左上迴紋針", imageIds = new[] { imageId }, operations = new[] { "rotated_rectangle" } });
            await client.Tool("halcon_ui_action", new { viewToken = Get(request.GetProperty("_meta"), "view_token"), action = "complete",
                payload = new { id = Get(request.GetProperty("structuredContent").GetProperty("interaction"), "id"), revision = 1,
                    submission_id = Contract.Id(), state = "completed", selections = new[] { new { id = Get(selection, "id"), revision = 1 } }, image_ids = Array.Empty<string>() } });
            const string body = """
                * Inputs and Golden are copied next to this script. Use this directory as CWD.
                read_tuple ('input-source.tup', ImageFile)
                read_image (Image, ImageFile)
                read_object (Golden, 'binding-golden.hobj')
                read_dict ('parameters.json', [], [], Parameters)
                get_dict_tuple (Parameters, 'min_score', MinScore)
                reduce_domain (Image, Golden, Template)
                threshold (Template, DarkGolden, 0, 94)
                connection (DarkGolden, GoldenComponents)
                select_shape_std (GoldenComponents, GoldenClip, 'max_area', 70)
                area_center (GoldenClip, GoldenArea, GoldenRow, GoldenColumn)
                area_center (Golden, DomainArea, DomainRow, DomainColumn)
                create_shape_model (Template, 'auto', -rad(180), rad(360), 'auto', 'auto', 'use_polarity', 30, 10, ModelID)
                set_shape_model_origin (ModelID, GoldenRow-DomainRow, GoldenColumn-DomainColumn)
                get_shape_model_contours (ModelContours, ModelID, 1)
                write_shape_model (ModelID, 'golden-model.shm')
                find_shape_model (Image, ModelID, -rad(180), rad(360), MinScore, 0, 0.5, 'least_squares', 0, 0.9, PoseRows, PoseColumns, Angles, Scores)
                * Native matching poses remain separate from measured foreground centroids.
                threshold (Image, Dark, 0, 94)
                connection (Dark, Components)
                select_shape (Components, Significant, 'area', 'and', GoldenArea*0.5, GoldenArea*2)
                area_center (Significant, Areas, CenterRows, CenterColumns)
                Rows := PoseRows
                Columns := PoseColumns
                gen_empty_obj (Contours)
                for Index := 0 to |Scores|-1 by 1
                    Distances := (CenterRows-PoseRows[Index])*(CenterRows-PoseRows[Index])+(CenterColumns-PoseColumns[Index])*(CenterColumns-PoseColumns[Index])
                    if (min(Distances) < 225)
                        tuple_find (Distances, min(Distances), Nearest)
                        Rows[Index] := CenterRows[Nearest[0]]
                        Columns[Index] := CenterColumns[Nearest[0]]
                    endif
                    vector_angle_to_rigid (0, 0, 0, PoseRows[Index], PoseColumns[Index], Angles[Index], Pose)
                    affine_trans_contour_xld (ModelContours, Transformed, Pose)
                    concat_obj (Contours, Transformed, Contours)
                endfor
                write_tuple ([|Scores|, min(Scores), max(Scores)], 'summary.tup')
                write_tuple (Rows, 'centroid-rows.tup')
                write_tuple (Columns, 'centroid-columns.tup')
                write_tuple (PoseRows, 'native-rows.tup')
                write_tuple (PoseColumns, 'native-columns.tup')
                write_tuple (Scores, 'scores.tup')
                write_tuple (Angles, 'angles.tup')
                write_object (Contours, 'contours.hobj')
                clear_shape_model (ModelID)
                """;
            var saved = await client.Tool("halcon_save_script", new { sessionId = sid, engine, name = "clip_matching." + engine,
                script = body, sourceFormat = "body", userFormatStatement = "Use " + engine });
            var outputs = new[] { new Output("summary.tup", "tuple"), new("centroid-rows.tup", "tuple"), new("centroid-columns.tup", "tuple"),
                new("native-rows.tup", "tuple"), new("native-columns.tup", "tuple"), new("scores.tup", "tuple"), new("angles.tup", "tuple"),
                new("contours.hobj", "xld", "source", "centroid-rows.tup", "centroid-columns.tup"), new("golden-model.shm", "model") };
            var started = await client.Tool("halcon_run_script", new { sessionId = sid, scriptVersionId = Get(saved, "id"),
                inputs = new[] { new { name = "source", kind = "image", id = imageId } },
                selections = new[] { new { name = "golden", selectionId = Get(selection, "id"), revision = 1 } },
                parameters = new { min_score = .5 }, outputs });
            var run = await client.WaitForRun(sid, Get(started, "id"));
            Assert.True(run.Result.State == "completed", run.Result.Message);
            runId = run.Id;
            Assert.Equal(13, ((JsonElement)run.Result.Data!).GetProperty("_items").GetArrayLength());
            var reference = await client.Tool("halcon_import_file", new { sessionId = sid,
                path = Path.Combine(Root, "tests/fixtures/clip-acceptance.json"), kind = "acceptance" });
            evaluation = await client.Tool("halcon_evaluate_run", new { sessionId = sid, runId,
                checks = new[] { new NumericCheck("summary.tup", Expected: 13), new("summary.tup", Index: 1, Minimum: .5) },
                positions = new PositionCheck("centroid-rows.tup", "centroid-columns.tup", Get(reference, "id")) });
            Assert.Equal("passed", Get(evaluation, "verification"));
            Assert.Equal(13, evaluation.GetProperty("positions").GetProperty("matched").GetInt32());
            Assert.Equal("passed", (await client.WaitForRun(sid, runId)).Result.Verification);
            var presented = await client.Call("halcon_present_result", new { sessionId = sid, runId });
            var summary = presented.GetProperty("structuredContent");
            Assert.Equal("ready", Get(summary, "delivery_state"));
            Assert.Equal(2, presented.GetProperty("content").EnumerateArray().Count(c => Get(c, "type") == "resource_link"));
            var files = summary.GetProperty("script_and_zip");
            Assert.EndsWith("." + engine, Get(files[0], "name"));
            Assert.EndsWith(".zip", Get(files[1], "name"));
            Assert.True(File.Exists(Get(files[0], "path")));
            Assert.True(File.Exists(Get(files[1], "path")));
            var repeated = await client.Tool("halcon_present_result", new { sessionId = sid, runId });
            Assert.Equal(Get(summary, "delivery_id"), Get(repeated, "delivery_id"));
            var task = await client.Tool("halcon_get_task", new { sessionId = sid });
            Assert.Contains(task.GetProperty("deliveries").EnumerateArray(), d => Get(d, "id") == Get(summary, "delivery_id"));
            AssertChatPngs(presented);
            string png = Get(presented.GetProperty("content").EnumerateArray().Single(c => Get(c, "type") == "image"), "data");
            await File.WriteAllBytesAsync(Path.Combine(Evidence, "clip-v3-" + engine + ".png"), Convert.FromBase64String(png));
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
            var page = await browser.NewPageAsync();
            int colored = await page.EvaluateAsync<int>("""
                async data => { const image = new Image(); image.src='data:image/png;base64,'+data; await image.decode();
                  const canvas = document.createElement('canvas'); canvas.width=image.width; canvas.height=image.height;
                  const ctx=canvas.getContext('2d'); ctx.drawImage(image,0,0); const p=ctx.getImageData(0,0,canvas.width,canvas.height).data;
                  let n=0; for(let i=0;i<p.length;i+=4) if(p[i+1]>p[i]+60 && p[i+1]>p[i+2]+40) n++; return n; }
                """, png);
            Assert.InRange(colored, 2000, 30000);
            zip = Get(files[1], "path");
        }
        finally { await client.DisposeAsync(); }
        string moved = Path.Combine(Evidence, "clip-moved-" + engine + "-" + Contract.Id());
        ZipFile.ExtractToDirectory(zip, moved);
        File.Delete(Path.Combine(moved, "summary.tup"));
        await ExecuteNative(Path.Combine(moved, "clip_matching." + engine));
        Assert.Contains("13", await File.ReadAllTextAsync(Path.Combine(moved, "summary.tup")));
        Contract.Write(Path.Combine(Evidence, "clip-v3-" + engine + ".json"), new { sessionId = sid, runId, engine, moved,
            verification = evaluation, nativeExecutionWithoutServer = true, hostAcceptance = "not_exercised_by_this_regression" });
    }
}
