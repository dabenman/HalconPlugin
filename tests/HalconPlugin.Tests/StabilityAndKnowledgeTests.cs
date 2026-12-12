using System.Text.Json;
using Xunit;

namespace HalconPlugin.Tests;

public sealed partial class AcceptanceTests
{
    [Fact]
    public async Task HealthChecksDiagnosticsAndBurstKnowledgeQueriesStayStable()
    {
        var client = Open("v3-stability");
        try
        {
            await client.Start();

            // 1. halcon_ping (no sessionId)
            var ping = await client.Tool("halcon_ping", new { });
            Assert.True(ping.GetProperty("ok").GetBoolean());
            Assert.True(ping.GetProperty("pid").GetInt32() > 0);
            Assert.Equal("stdio", ping.GetProperty("transport").GetString());

            // 2. halcon_get_server_status (no sessionId) + verify server.log created
            var status = await client.Tool("halcon_get_server_status", new { });
            string logFile = status.GetProperty("log_file").GetString()!;
            Assert.True(File.Exists(logFile), $"Expected log file at {logFile}");
            Assert.True(status.GetProperty("total_requests").GetInt64() >= 1);

            // 3. Burst test: 100 consecutive knowledge queries with zero failures
            for (int i = 0; i < 100; i++)
            {
                var res = await client.Tool("halcon_search_knowledge", new { query = "find_shape_model", limit = 2 });
                Assert.True(res.GetProperty("matches").GetArrayLength() >= 1, $"Empty result on burst iteration {i}");
            }

            var after = await client.Tool("halcon_get_server_status", new { });
            Assert.True(after.GetProperty("total_requests").GetInt64() >= 102);
            Assert.Equal(0, after.GetProperty("error_count").GetInt64());
            Assert.Equal("ready", after.GetProperty("knowledge_index_status").GetString());
            Assert.True(after.GetProperty("knowledge_doc_count").GetInt32() > 100);
        }
        finally
        {
            await client.DisposeAsync();
        }
    }

    [Fact]
    public async Task KnowledgeRankingSchemaBoundsPaginationStructuredRefsAndSolutionGuideWork()
    {
        var client = Open("v3-knowledge-hal003-006");
        try
        {
            await client.Start();

            // 1. HAL-003: exact operator ranking for "find_shape_model least_squares"
            var ranked = await client.Tool("halcon_search_knowledge", new
            {
                query = "find_shape_model least_squares",
                limit = 2
            });
            var hits = ranked.GetProperty("matches");
            Assert.Equal(2, hits.GetArrayLength());
            Assert.Equal("find_shape_model", hits[0].GetProperty("title").GetString());
            Assert.Equal("operator_reference", hits[0].GetProperty("source_type").GetString());
            Assert.Equal("find_shape_model_3d", hits[1].GetProperty("title").GetString());

            // PascalCase .NET method query -> ranks find_shape_model #1
            var pascal = await client.Tool("halcon_search_knowledge", new
            {
                query = "FindShapeModel",
                limit = 3
            });
            Assert.Equal("find_shape_model", pascal.GetProperty("matches")[0].GetProperty("title").GetString());

            // 2. HAL-004: verify explicit schema bounds on halcon_read_knowledge + pagination fields + count=241 rejection
            var toolsList = await client.Request("tools/list", new { });
            var readTool = toolsList.GetProperty("tools").EnumerateArray()
                .First(t => t.GetProperty("name").GetString() == "halcon_read_knowledge");
            var countSchema = readTool.GetProperty("inputSchema").GetProperty("properties").GetProperty("count");
            Assert.Equal(1, countSchema.GetProperty("minimum").GetInt32());
            Assert.Equal(240, countSchema.GetProperty("maximum").GetInt32());

            string fsmId = hits[0].GetProperty("id").GetString()!;
            var page1 = await client.Tool("halcon_read_knowledge", new { id = fsmId, offset = 0, count = 60 });
            Assert.Equal(0, page1.GetProperty("offset").GetInt32());
            Assert.Equal(60, page1.GetProperty("count").GetInt32());
            Assert.True(page1.GetProperty("total_lines").GetInt32() > 60);
            Assert.True(page1.GetProperty("has_more").GetBoolean());
            Assert.Equal(60, page1.GetProperty("next_offset").GetInt32());

            string err = await client.Error("halcon_read_knowledge", new { id = fsmId, offset = 0, count = 241 });
            Assert.Equal("invalid_range", err);

            // 3. HAL-005: structured operator reference + single parameter extraction + search inside doc
            var opRef = await client.Tool("halcon_get_operator_reference", new
            {
                operatorName = "find_shape_model",
                sections = new[] { "signature", "parameters" },
                parameterName = "Greediness"
            });
            Assert.Equal("find_shape_model", opRef.GetProperty("operator").GetString());
            Assert.True(opRef.GetProperty("sections").TryGetProperty("signature", out _));
            Assert.True(opRef.GetProperty("sections").TryGetProperty("parameters", out _));
            string greediness = opRef.GetProperty("parameter_detail").GetString()!;
            Assert.Contains("Greediness", greediness, StringComparison.OrdinalIgnoreCase);

            var inDoc = await client.Tool("halcon_search_in_document", new
            {
                operatorName = "find_shape_model",
                query = "least_squares",
                contextLines = 5,
                maxMatches = 5
            });
            Assert.True(inDoc.GetProperty("match_count").GetInt32() >= 1);
            Assert.Contains("least_squares", inDoc.GetProperty("matches")[0].GetProperty("excerpt").GetString()!, StringComparison.OrdinalIgnoreCase);

            // 4. HAL-006: related operators, related examples, citations, and Solution Guide PDF search
            var relOps = await client.Tool("halcon_find_related_operators", new { operatorName = "find_shape_model" });
            var preds = relOps.GetProperty("predecessors").EnumerateArray().Select(e => e.GetString()).ToArray();
            var succs = relOps.GetProperty("successors").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("create_shape_model", preds);
            Assert.Contains("clear_shape_model", succs);

            var relEx = await client.Tool("halcon_find_related_examples", new { operatorName = "find_shape_model", limit = 5 });
            Assert.True(relEx.GetProperty("count").GetInt32() >= 1);

            var knnRefs = await client.Tool("halcon_get_operator_references", new { operatorName = "add_sample_class_knn" });
            var official = knnRefs.GetProperty("official_citations").EnumerateArray().ToArray();
            Assert.NotEmpty(official);
            Assert.Equal("official_halcon_reference", official[0].GetProperty("provenance").GetString());

            var fsmRefs = await client.Tool("halcon_get_operator_references", new { operatorName = "find_shape_model" });
            var curated = fsmRefs.GetProperty("curated_literature_recommendations").EnumerateArray().ToArray();
            Assert.NotEmpty(curated);
            Assert.Equal("curated_literature_recommendation", curated[0].GetProperty("provenance").GetString());
            Assert.NotEmpty(fsmRefs.GetProperty("related_solution_guides").EnumerateArray().ToArray());

            var guideSearch = await client.Tool("halcon_search_solution_guide", new
            {
                query = "shape-based matching pyramid",
                limit = 5
            });
            var gMatches = guideSearch.GetProperty("matches").EnumerateArray().ToArray();
            Assert.NotEmpty(gMatches);
            Assert.Contains(gMatches, m => m.GetProperty("guide").GetString()!.Contains("matching", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await client.DisposeAsync();
        }
    }
}
