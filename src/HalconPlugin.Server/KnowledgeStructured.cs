using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace HalconPlugin;

public sealed partial class Knowledge
{
    static readonly Dictionary<string, string> SectionIdMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sec_name"] = "name",
        ["sec_synopsis"] = "signature",
        ["sec_description"] = "description",
        ["sec_execution"] = "execution",
        ["sec_parameters"] = "parameters",
        ["sec_example_all"] = "example",
        ["sec_result"] = "result",
        ["sec_predecessors"] = "predecessors",
        ["sec_successors"] = "successors",
        ["sec_alternatives"] = "alternatives",
        ["sec_see"] = "see_also",
        ["sec_references"] = "references",
        ["sec_attention"] = "attention",
        ["sec_module"] = "module"
    };

    static readonly Dictionary<string, string[]> CuratedLiteratureByTopic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["shape_model"] =
        [
            "Carsten Steger (2002), \"Occlusion, Clutter, and Illumination Invariant Object Recognition\", ISPRS Commission III Symposium / International Archives of Photogrammetry and Remote Sensing (Vol. XXXIV, Part 3A, pp. 345-350).",
            "Carsten Steger (2001), \"Similarity Measures for Occlusion, Clutter, and Illumination Invariant Object Recognition\", DAGM Pattern Recognition Symposium, LNCS 2191, pp. 148-154.",
            "Carsten Steger, Markus Ulrich, Christian Wiedemann (2018), \"Machine Vision Algorithms and Applications\" (2nd ed., Wiley-VCH) — Chapter on Template & Shape-Based Matching."
        ],
        ["subpixel_edges"] =
        [
            "Carsten Steger (2000), \"Subpixel-Precise Extraction of Lines and Edges\", International Archives of Photogrammetry and Remote Sensing (Vol. XXXIII, Part B3, pp. 141-156).",
            "Carsten Steger (1998), \"An Unbiased Detector of Curvilinear Structures\", IEEE Transactions on Pattern Analysis and Machine Intelligence (TPAMI), 20(2), 113-125."
        ],
        ["ncc_model"] =
        [
            "J. P. Lewis (1995), \"Fast Normalized Cross-Correlation\", Vision Interface.",
            "Carsten Steger, Markus Ulrich, Christian Wiedemann (2018), \"Machine Vision Algorithms and Applications\" (2nd ed., Wiley-VCH) — Gray-Value Matching & NCC."
        ],
        ["metrology"] =
        [
            "Carsten Steger, Markus Ulrich, Christian Wiedemann (2018), \"Machine Vision Algorithms and Applications\" (2nd ed., Wiley-VCH) — 1D/2D Measuring and Metrology Alignment."
        ],
        ["photometric_stereo"] =
        [
            "Robert J. Woodham (1980), \"Photometric Method for Determining Surface Orientation from Multiple Images\", Optical Engineering, 19(1), 139-144."
        ]
    };

    static (string OperatorName, string FilePath, string Location, string Version, string RawHtml, string Sha256) LoadOperatorHtml(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            throw new PluginException("invalid_operator", "Provide a HALCON operator name (e.g., find_shape_model or FindShapeModel).");

        string op = NormalizeOperatorName(rawName);
        if (!Regex.IsMatch(op, @"^[a-z0-9_]+$"))
            throw new PluginException("invalid_operator", $"Invalid operator name '{rawName}'.");

        var (_, docs, _, version) = ResolveDocInstall();
        string operatorsDir = Path.Combine(docs, "reference", "operators");
        string file = Path.Combine(operatorsDir, op + ".html");
        if (!File.Exists(file))
            throw new PluginException("not_found", $"Operator reference '{op}' not found in local HALCON {version} documentation.");

        string location = "docs/" + Path.GetRelativePath(docs, file).Replace('\\', '/');
        return (op, file, location, version, File.ReadAllText(file), Contract.Hash(file));
    }

    static string SourceIdForLocation(string location) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(location)))[..24];

    static Dictionary<string, (string Text, string RawHtml)> ParseHtmlSections(string html)
    {
        var sections = new Dictionary<string, (string Text, string RawHtml)>(StringComparer.OrdinalIgnoreCase);
        var matches = SectionHeaderRegex().Matches(html);
        for (int i = 0; i < matches.Count; i++)
        {
            string secId = matches[i].Groups[1].Value;
            if (!SectionIdMap.TryGetValue(secId, out string? key))
                key = secId.StartsWith("sec_", StringComparison.OrdinalIgnoreCase) ? secId[4..].ToLowerInvariant() : secId.ToLowerInvariant();

            int start = matches[i].Index + matches[i].Length;
            int end = i + 1 < matches.Count ? matches[i + 1].Index : html.Length;
            if (key == "module")
            {
                int footer = html.IndexOf("<div class=\"footer", start, StringComparison.OrdinalIgnoreCase);
                if (footer >= start && footer < end) end = footer;
                int hr = html.IndexOf("<hr", start, StringComparison.OrdinalIgnoreCase);
                if (hr >= start && hr < end) end = hr;
            }
            string rawSlice = html[start..end];
            string cleanText = CleanSectionHtml(rawSlice, stripOtherLanguages: key is "signature" or "parameters" or "predecessors" or "successors" or "alternatives" or "see_also");
            sections[key] = (cleanText, rawSlice);
        }
        return sections;
    }

    static string CleanSectionHtml(string html, bool stripOtherLanguages = false)
    {
        string working = HtmlScriptRegex().Replace(html, "");
        if (stripOtherLanguages)
        {
            // Keep HDevelop & .NET labels readable without 5x C/C++/Python inline duplication.
            working = NonPrimaryLangSpanRegex().Replace(working, "");
        }
        working = HtmlLineRegex().Replace(working, "\n");
        working = HtmlTagRegex().Replace(working, " ");
        working = WebUtility.HtmlDecode(working);
        return string.Join('\n', working.Split('\n')
            .Select(line => MultiSpaceRegex().Replace(line.Trim(), " "))
            .Where(line => line.Length > 0));
    }

    static string? ExtractParameterBlock(string rawParametersHtml, string parameterName)
    {
        var blocks = ParBlockSplitRegex().Split(rawParametersHtml);
        foreach (string block in blocks)
        {
            var idMatch = ParNameIdRegex().Match(block);
            string? spanId = idMatch.Success ? idMatch.Groups[1].Value : null;
            if (spanId is not null && spanId.Equals(parameterName, StringComparison.OrdinalIgnoreCase))
                return CleanSectionHtml(block, stripOtherLanguages: false);

            if (Regex.IsMatch(block, $@">\s*{Regex.Escape(parameterName)}\s*<", RegexOptions.IgnoreCase))
                return CleanSectionHtml(block, stripOtherLanguages: false);
        }
        return null;
    }

    public Task<object> GetOperatorReference(string operatorName, string[]? sections = null,
        string? parameterName = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var (op, _, location, version, rawHtml, sha256) = LoadOperatorHtml(operatorName);
        var parsed = ParseHtmlSections(rawHtml);

        var selected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (sections is { Length: > 0 })
        {
            foreach (string s in sections)
            {
                if (string.IsNullOrWhiteSpace(s)) continue;
                string key = s.Trim().ToLowerInvariant();
                if (key == "synopsis") key = "signature";
                if (key == "example_all") key = "example";
                if (key == "see") key = "see_also";
                if (parsed.TryGetValue(key, out var val))
                    selected[key] = val.Text;
            }
        }
        else
        {
            foreach (var kv in parsed)
                selected[kv.Key] = kv.Value.Text;
        }

        string? matchedParam = null;
        if (!string.IsNullOrWhiteSpace(parameterName) && parsed.TryGetValue("parameters", out var paramSec))
            matchedParam = ExtractParameterBlock(paramSec.RawHtml, parameterName.Trim());

        return Task.FromResult<object>(new
        {
            @operator = op,
            version,
            location,
            source_id = SourceIdForLocation(location),
            sha256,
            available_sections = parsed.Keys.ToArray(),
            requested_parameter = string.IsNullOrWhiteSpace(parameterName) ? null : parameterName.Trim(),
            parameter_detail = matchedParam,
            sections = selected
        });
    }

    public async Task<object> SearchInDocument(string? id, string? operatorName, string query,
        int contextLines = 10, int maxMatches = 15, CancellationToken cancellation = default)
    {
        if (contextLines is < 0 or > 50)
            throw new PluginException("invalid_range", "Use contextLines between 0 and 50.");
        if (maxMatches is < 1 or > 50)
            throw new PluginException("invalid_range", "Use maxMatches between 1 and 50.");
        if (string.IsNullOrWhiteSpace(query))
            throw new PluginException("invalid_query", "Provide a non-empty search query.");

        string docId, title, location, version, sha256, fullText;
        if (!string.IsNullOrWhiteSpace(operatorName))
        {
            var opDoc = LoadOperatorHtml(operatorName);
            docId = SourceIdForLocation(opDoc.Location);
            title = opDoc.OperatorName;
            location = opDoc.Location;
            version = opDoc.Version;
            sha256 = opDoc.Sha256;
            int material = opDoc.RawHtml.IndexOf("<h1", StringComparison.OrdinalIgnoreCase);
            fullText = CleanSectionHtml(material >= 0 ? opDoc.RawHtml[material..] : opDoc.RawHtml, stripOtherLanguages: false);
        }
        else if (!string.IsNullOrWhiteSpace(id))
        {
            if (id is "halcon-development" or "halcon-execution")
            {
                string file = Path.Combine(AppContext.BaseDirectory, "guide", id + ".md");
                fullText = await File.ReadAllTextAsync(file, cancellation);
                docId = id;
                title = id;
                location = "plugin/guide/" + id + ".md";
                version = typeof(Knowledge).Assembly.GetName().Version?.ToString(3) ?? "0.3.7";
                sha256 = Contract.Hash(file);
            }
            else
            {
                await EnsureIndex(cancellation);
                using var db = store.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "SELECT version,source,title,body,hash FROM knowledge WHERE id=$id";
                cmd.Parameters.AddWithValue("$id", id);
                using var row = cmd.ExecuteReader();
                if (!row.Read())
                    throw new PluginException("not_found", "Use a valid document id or operatorName.");
                docId = id;
                version = row.GetString(0);
                location = row.GetString(1);
                title = row.GetString(2);
                fullText = row.GetString(3);
                sha256 = row.GetString(4);
            }
        }
        else
        {
            throw new PluginException("invalid_query", "Provide either id or operatorName.");
        }

        string[] lines = fullText.Split('\n');
        string trimmed = query.Trim();
        string[] tokens = TermRegex().Matches(trimmed).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var hitLines = new List<int>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                (tokens.Length > 1 && tokens.All(t => lines[i].Contains(t, StringComparison.OrdinalIgnoreCase))))
                hitLines.Add(i);
        }
        if (hitLines.Count == 0 && tokens.Length > 0)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                if (tokens.Any(t => lines[i].Contains(t, StringComparison.OrdinalIgnoreCase)))
                    hitLines.Add(i);
            }
        }

        // Merge overlapping context windows around matched lines.
        var windows = new List<(int FirstHit, int Start, int End)>();
        foreach (int hit in hitLines)
        {
            int s = Math.Max(0, hit - contextLines);
            int e = Math.Min(lines.Length - 1, hit + contextLines);
            if (windows.Count > 0 && s <= windows[^1].End + 1)
            {
                var prev = windows[^1];
                windows[^1] = (prev.FirstHit, prev.Start, Math.Max(prev.End, e));
            }
            else
            {
                windows.Add((hit, s, e));
                if (windows.Count >= maxMatches) break;
            }
        }

        var matches = windows.Select(w => new
        {
            line = w.FirstHit + 1,
            start_line = w.Start + 1,
            end_line = w.End + 1,
            excerpt = string.Join('\n', lines[w.Start..(w.End + 1)])
        }).ToArray();

        return new
        {
            id = docId,
            title,
            location,
            version,
            sha256,
            total_lines = lines.Length,
            match_count = hitLines.Count,
            matches
        };
    }

    public Task<object> FindRelatedOperators(string operatorName, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var (op, _, location, version, rawHtml, _) = LoadOperatorHtml(operatorName);
        var parsed = ParseHtmlSections(rawHtml);

        string[] ExtractOps(string sectionKey)
        {
            if (!parsed.TryGetValue(sectionKey, out var sec)) return [];
            var ops = new List<string>();
            foreach (Match m in HrefHtmlRegex().Matches(sec.RawHtml))
            {
                string name = m.Groups[1].Value;
                if (name.Equals(op, StringComparison.OrdinalIgnoreCase) || char.IsUpper(name[0]))
                    continue;
                if (!ops.Contains(name, StringComparer.OrdinalIgnoreCase))
                    ops.Add(name);
            }
            return ops.ToArray();
        }

        return Task.FromResult<object>(new
        {
            @operator = op,
            version,
            location,
            module = parsed.TryGetValue("module", out var mod) ? mod.Text : null,
            predecessors = ExtractOps("predecessors"),
            successors = ExtractOps("successors"),
            alternatives = ExtractOps("alternatives"),
            see_also = ExtractOps("see_also")
        });
    }

    public async Task<object> FindRelatedExamples(string operatorName, int limit = 10, CancellationToken cancellation = default)
    {
        if (limit is < 1 or > 30)
            throw new PluginException("invalid_limit", "Use a limit between 1 and 30.");
        string op = NormalizeOperatorName(operatorName);
        if (string.IsNullOrWhiteSpace(op))
            throw new PluginException("invalid_operator", "Provide a HALCON operator name.");

        await EnsureIndex(cancellation);
        using var db = store.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id,version,source,title,snippet(knowledge,4,'[',']',' … ',28),hash
            FROM knowledge
            WHERE knowledge MATCH $query AND source LIKE 'examples/%'
            ORDER BY bm25(knowledge,0,0,0,12,1,0), id
            LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$query", $"\"{op}\"");
        cmd.Parameters.AddWithValue("$limit", limit);
        using var reader = cmd.ExecuteReader();
        var matches = new List<object>();
        while (reader.Read())
        {
            matches.Add(new
            {
                id = reader.GetString(0),
                version = reader.GetString(1),
                location = reader.GetString(2),
                title = reader.GetString(3),
                excerpt = reader.GetString(4),
                sha256 = reader.GetString(5)
            });
        }
        return new { @operator = op, count = matches.Count, matches };
    }

    public Task<object> GetOperatorReferences(string operatorName, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var (root, _, location, version, rawHtml, sha256) = ResolveOperatorWithRoot(operatorName);
        string op = NormalizeOperatorName(operatorName);
        var parsed = ParseHtmlSections(rawHtml);

        var officialCitations = new List<object>();
        if (parsed.TryGetValue("references", out var refSec) && !string.IsNullOrWhiteSpace(refSec.Text))
        {
            foreach (string line in refSec.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                officialCitations.Add(new
                {
                    provenance = "official_halcon_reference",
                    citation = line
                });
            }
        }

        string moduleText = parsed.TryGetValue("module", out var modSec) ? modSec.Text : "";
        var guideDir = Path.Combine(root, "doc_en_US", "pdf", "solution_guide");
        var relatedGuides = new List<object>();
        if (Directory.Exists(guideDir))
        {
            foreach (string pdf in Directory.EnumerateFiles(guideDir, "*.pdf"))
            {
                string fileName = Path.GetFileName(pdf);
                bool matches = IsGuideRelevant(op, moduleText, fileName);
                if (matches)
                {
                    relatedGuides.Add(new
                    {
                        provenance = "official_halcon_solution_guide",
                        guide = fileName,
                        location = "pdf/solution_guide/" + fileName
                    });
                }
            }
        }

        var curated = new List<object>();
        void AddTopic(string topic)
        {
            if (!CuratedLiteratureByTopic.TryGetValue(topic, out var refs)) return;
            foreach (var r in refs)
            {
                curated.Add(new
                {
                    provenance = "curated_literature_recommendation",
                    disclaimer = "Background academic reference related to the operator family; not extracted verbatim from the HALCON operator HTML page unless also listed under official_citations.",
                    citation = r
                });
            }
        }
        if (op.Contains("shape_model", StringComparison.OrdinalIgnoreCase) || op.Contains("shape_trans", StringComparison.OrdinalIgnoreCase))
            AddTopic("shape_model");
        if (op.Contains("edges", StringComparison.OrdinalIgnoreCase) || op.Contains("lines", StringComparison.OrdinalIgnoreCase))
            AddTopic("subpixel_edges");
        if (op.Contains("ncc_model", StringComparison.OrdinalIgnoreCase))
            AddTopic("ncc_model");
        if (op.Contains("metrology", StringComparison.OrdinalIgnoreCase) || op.Contains("measure_", StringComparison.OrdinalIgnoreCase))
            AddTopic("metrology");
        if (op.Contains("photometric_stereo", StringComparison.OrdinalIgnoreCase))
            AddTopic("photometric_stereo");

        return Task.FromResult<object>(new
        {
            @operator = op,
            version,
            location,
            sha256,
            module = moduleText,
            official_citations = officialCitations,
            related_solution_guides = relatedGuides,
            curated_literature_recommendations = curated
        });
    }

    static (string Root, string Docs, string Location, string Version, string RawHtml, string Sha256) ResolveOperatorWithRoot(string rawName)
    {
        var (root, docs, _, _) = ResolveDocInstall();
        var loaded = LoadOperatorHtml(rawName);
        return (root, docs, loaded.Location, loaded.Version, loaded.RawHtml, loaded.Sha256);
    }

    static bool IsGuideRelevant(string op, string moduleText, string fileName)
    {
        string combined = (op + " " + moduleText).ToLowerInvariant();
        return fileName.ToLowerInvariant() switch
        {
            var f when f.Contains("matching") => combined.Contains("match") || combined.Contains("shape") || combined.Contains("ncc"),
            var f when f.Contains("2d_data_codes") => combined.Contains("data_code") || combined.Contains("bar_code"),
            var f when f.Contains("classification") => combined.Contains("class_") || combined.Contains("mlp") || combined.Contains("gmm") || combined.Contains("svm") || combined.Contains("knn") || combined.Contains("ocr") || combined.Contains("dl_"),
            var f when f.Contains("1d_measuring") => combined.Contains("measure_"),
            var f when f.Contains("2d_measuring") => combined.Contains("metrology"),
            var f when f.Contains("3d_vision") => combined.Contains("3d") || combined.Contains("photometric") || combined.Contains("surface_model"),
            var f when f.Contains("image_acquisition") => combined.Contains("framegrabber"),
            _ => fContainsBasics(fileName)
        };
        static bool fContainsBasics(string name) => name.Equals("solution_guide_i.pdf", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> SearchSolutionGuide(string query, string? guide = null, int limit = 8,
        CancellationToken cancellation = default)
    {
        if (limit is < 1 or > 20)
            throw new PluginException("invalid_limit", "Use a limit between 1 and 20.");
        string[] words = TermRegex().Matches(query ?? "").Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        if (words.Length == 0)
            throw new PluginException("invalid_query", "Provide keywords to search HALCON Solution Guides.");

        await EnsureSolutionGuideIndex(cancellation);
        using var db = store.Open();
        using var cmd = db.CreateCommand();
        string guideFilter = string.IsNullOrWhiteSpace(guide) ? "" : " AND guide LIKE $guide";
        cmd.CommandText = $"""
            SELECT id,version,guide,page,title,snippet(solution_guides,5,'[',']',' … ',28),hash
            FROM solution_guides
            WHERE solution_guides MATCH $query{guideFilter}
            ORDER BY bm25(solution_guides,0,0,0,0,6,1,0), guide, CAST(page AS INTEGER)
            LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$query", string.Join(" OR ", words.Select(w => $"\"{w}\"")));
        if (!string.IsNullOrWhiteSpace(guide))
            cmd.Parameters.AddWithValue("$guide", "%" + guide.Trim() + "%");
        cmd.Parameters.AddWithValue("$limit", limit);

        using var reader = cmd.ExecuteReader();
        var matches = new List<object>();
        while (reader.Read())
        {
            string guideName = reader.GetString(2);
            matches.Add(new
            {
                id = reader.GetString(0),
                version = reader.GetString(1),
                guide = guideName,
                page = int.TryParse(reader.GetString(3), out int p) ? p : 0,
                title = reader.GetString(4),
                excerpt = reader.GetString(5),
                location = "pdf/solution_guide/" + guideName,
                sha256 = reader.GetString(6)
            });
        }
        return new { query = query!.Trim(), guide = string.IsNullOrWhiteSpace(guide) ? null : guide.Trim(), matches };
    }

    async Task EnsureSolutionGuideIndex(CancellationToken cancellation)
    {
        if (pdfReady && solutionGuideCount > 0)
            return;
        await pdfBuild.WaitAsync(cancellation);
        try
        {
            if (pdfReady && solutionGuideCount > 0)
                return;
            var (root, _, _, version) = ResolveDocInstall();
            string guideDir = Path.Combine(root, "doc_en_US", "pdf", "solution_guide");
            if (!Directory.Exists(guideDir))
                throw new PluginException("knowledge_unavailable", "Local HALCON Solution Guide PDFs (doc_en_US/pdf/solution_guide) were not found.");

            string[] pdfs = Directory.GetFiles(guideDir, "*.pdf", SearchOption.TopDirectoryOnly).OrderBy(p => p).ToArray();
            string stamp = $"{PdfIndexVersion}|{version}|{guideDir}|{pdfs.Length}";
            using var db = store.Open();
            using var tx = db.BeginTransaction();
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT value FROM settings WHERE name='solution_guides'";
            if (cmd.ExecuteScalar() as string != stamp)
            {
                cmd.CommandText = "DELETE FROM solution_guides";
                cmd.ExecuteNonQuery();
                cmd.CommandText = "INSERT INTO solution_guides(id,version,guide,page,title,body,hash) VALUES ($id,$version,$guide,$page,$title,$body,$hash)";
                var idP = cmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
                cmd.Parameters.AddWithValue("$version", version);
                var guideP = cmd.Parameters.Add("$guide", Microsoft.Data.Sqlite.SqliteType.Text);
                var pageP = cmd.Parameters.Add("$page", Microsoft.Data.Sqlite.SqliteType.Text);
                var titleP = cmd.Parameters.Add("$title", Microsoft.Data.Sqlite.SqliteType.Text);
                var bodyP = cmd.Parameters.Add("$body", Microsoft.Data.Sqlite.SqliteType.Text);
                var hashP = cmd.Parameters.Add("$hash", Microsoft.Data.Sqlite.SqliteType.Text);

                foreach (string pdf in pdfs)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string fileName = Path.GetFileName(pdf);
                    string hash = Contract.Hash(pdf);
                    using var doc = PdfDocument.Open(pdf);
                    foreach (var page in doc.GetPages())
                    {
                        cancellation.ThrowIfCancellationRequested();
                        string text = page.Text ?? "";
                        if (text.Length < 40) continue;
                        string pageStr = page.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        idP.Value = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{fileName}#p{pageStr}")))[..24];
                        guideP.Value = fileName;
                        pageP.Value = pageStr;
                        titleP.Value = $"{Path.GetFileNameWithoutExtension(fileName)} (p.{pageStr})";
                        bodyP.Value = text;
                        hashP.Value = hash;
                        cmd.ExecuteNonQuery();
                    }
                }

                cmd.Parameters.Clear();
                cmd.CommandText = "INSERT OR REPLACE INTO settings(name,value) VALUES ('solution_guides',$stamp)";
                cmd.Parameters.AddWithValue("$stamp", stamp);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            using var countCmd = db.CreateCommand();
            countCmd.CommandText = "SELECT COUNT(*) FROM solution_guides";
            solutionGuideCount = Convert.ToInt32(countCmd.ExecuteScalar() ?? 0);
            pdfReady = true;
        }
        finally { pdfBuild.Release(); }
    }

    [GeneratedRegex(@"<h2\b[^>]*\bid=""([^""]+)""[^>]*>.*?</h2>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SectionHeaderRegex();
    [GeneratedRegex(@"<span\s+data-if=""(?:c|cpp|python)""[^>]*>.*?</span>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex NonPrimaryLangSpanRegex();
    [GeneratedRegex(@"<div\s+class=""par"">", RegexOptions.IgnoreCase)]
    private static partial Regex ParBlockSplitRegex();
    [GeneratedRegex(@"<span\s+id=""([^""]+)""\s+class=""parname"">", RegexOptions.IgnoreCase)]
    private static partial Regex ParNameIdRegex();
    [GeneratedRegex(@"href=""([a-z0-9_]+)\.html""", RegexOptions.IgnoreCase)]
    private static partial Regex HrefHtmlRegex();
    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultiSpaceRegex();
}
