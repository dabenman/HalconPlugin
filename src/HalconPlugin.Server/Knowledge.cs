using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HalconPlugin;

public sealed partial class Knowledge(Store store)
{
    readonly SemaphoreSlim build = new(1, 1);
    readonly SemaphoreSlim pdfBuild = new(1, 1);
    volatile bool ready;
    volatile bool pdfReady;
    volatile int documentCount;
    volatile int solutionGuideCount;
    string? indexError;
    const string IndexVersion = "5";
    const string PdfIndexVersion = "1";

    public string IndexStatus => ready ? "ready" : indexError is not null ? "error" : "not_built";
    public int DocumentCount => documentCount;
    public string? IndexError => indexError;
    public string SolutionGuideIndexStatus => pdfReady ? "ready" : "lazy_on_first_query";
    public int SolutionGuidePageCount => solutionGuideCount;

    static (string Root, string Docs, string Examples, string Version) ResolveDocInstall()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        string? root = null;
        string? examples = null;
        string? version = null;
        try
        {
            var install = new HalconInstallation();
            root = install.Root;
            examples = install.Examples;
        }
        catch
        {
            // Service isolation: allow documentation lookup even when halcon.dll/engine is unavailable.
            string? configured = Environment.GetEnvironmentVariable("HALCON_PLUGIN_ROOT");
            string? inherited = Environment.GetEnvironmentVariable("HALCONROOT");
            var candidates = new[]
            {
                configured,
                inherited?.Contains("26.11", StringComparison.OrdinalIgnoreCase) == true ? inherited : null,
                Path.Combine(user, "AppData", "Local", "Programs", "MVTec", "HALCON-26.11-Progress-Steady"),
                Path.Combine(programFiles, "MVTec", "HALCON-26.11-Progress-Steady")
            };
            root = candidates.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(Path.Combine(p, "doc_en_US", "html")));
            if (root is not null)
                examples = Environment.GetEnvironmentVariable("HALCON_PLUGIN_EXAMPLES") ??
                    Path.Combine(roaming, "MVTec", new DirectoryInfo(root).Name, "examples");
        }

        if (string.IsNullOrWhiteSpace(root))
            throw new PluginException("knowledge_unavailable", "Install HALCON 26.11 documentation or set HALCON_PLUGIN_ROOT.");

        string docs = Path.Combine(root, "doc_en_US", "html");
        if (!Directory.Exists(docs))
            throw new PluginException("knowledge_unavailable", "Install the HALCON English documentation (doc_en_US/html).");

        string halconDll = Path.Combine(root, "bin", "x64-win64", "halcon.dll");
        if (File.Exists(halconDll))
        {
            try { version = System.Diagnostics.FileVersionInfo.GetVersionInfo(halconDll).ProductVersion; } catch { }
        }
        return (root, docs, examples ?? "", version ?? HalconInstallation.Release);
    }

    public static string NormalizeOperatorName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string trimmed = raw.Trim();
        if (trimmed.Contains('_'))
            return trimmed.ToLowerInvariant();
        // Convert .NET PascalCase like FindShapeModel / HomMat2dRotate -> find_shape_model / hom_mat2d_rotate
        string snake = PascalSplit1Regex().Replace(trimmed, "$1_$2");
        snake = PascalSplit2Regex().Replace(snake, "$1_$2");
        return snake.ToLowerInvariant();
    }

    public static string ClassifySourceType(string location)
    {
        if (location.StartsWith("docs/reference/operators/", StringComparison.OrdinalIgnoreCase))
            return "operator_reference";
        if (location.StartsWith("docs/manuals/", StringComparison.OrdinalIgnoreCase))
            return "manual";
        if (location.StartsWith("examples/", StringComparison.OrdinalIgnoreCase))
            return "example";
        return "reference";
    }

    static string NormalizeSourceTypeFilter(string? sourceType)
    {
        if (string.IsNullOrWhiteSpace(sourceType)) return "all";
        return sourceType.Trim().ToLowerInvariant() switch
        {
            "all" => "all",
            "operator" or "operator_reference" or "operators" => "operator_reference",
            "manual" or "manuals" => "manual",
            "example" or "examples" => "example",
            "reference" or "references" => "reference",
            _ => throw new PluginException("invalid_source_type",
                "Supported sourceType values: all, operator_reference, manual, example, reference.")
        };
    }

    static int SourcePriority(string sourceType) => sourceType switch
    {
        "operator_reference" => 0,
        "reference" => 1,
        "manual" => 2,
        "example" => 3,
        _ => 4
    };

    public async Task<object> Search(string query, int limit, CancellationToken cancellation,
        string? operatorName = null, string? sourceType = null)
    {
        if (limit is < 1 or > 30)
            throw new PluginException("invalid_limit", "Use a search limit between 1 and 30.");
        string filterType = NormalizeSourceTypeFilter(sourceType);
        string[] rawWords = TermRegex().Matches(query ?? "").Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
        string normOp = NormalizeOperatorName(operatorName ?? "");

        var searchTerms = new List<string>();
        var exactCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(normOp))
        {
            searchTerms.Add(normOp);
            exactCandidates.Add(normOp);
        }
        foreach (string w in rawWords)
        {
            searchTerms.Add(w);
            string nw = NormalizeOperatorName(w);
            if (!string.IsNullOrWhiteSpace(nw))
            {
                searchTerms.Add(nw);
                if (nw.Contains('_'))
                    exactCandidates.Add(nw);
            }
        }
        string fullNorm = NormalizeOperatorName(query ?? "");
        if (!string.IsNullOrWhiteSpace(fullNorm) && fullNorm.Contains('_'))
            exactCandidates.Add(fullNorm);

        string[] uniqueTerms = searchTerms.Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToArray();
        if (uniqueTerms.Length == 0)
            throw new PluginException("invalid_query", "Enter an operator, procedure name, or keywords.");

        await EnsureIndex(cancellation);
        using var db = store.Open();

        var pool = new Dictionary<string, SearchCandidate>(StringComparer.OrdinalIgnoreCase);

        // 1. Direct exact-title lookup so exact operator docs are never dropped by FTS pool size.
        if (exactCandidates.Count > 0)
        {
            using var exactCmd = db.CreateCommand();
            var placeholders = new List<string>();
            int idx = 0;
            foreach (string ec in exactCandidates)
            {
                string pName = "$ex" + (idx++);
                placeholders.Add(pName);
                exactCmd.Parameters.AddWithValue(pName, ec);
            }
            exactCmd.CommandText = $"""
                SELECT id,version,source,title,substr(body,1,400),body,hash
                FROM knowledge
                WHERE lower(title) IN ({string.Join(',', placeholders)})
                LIMIT 30
                """;
            using var exReader = exactCmd.ExecuteReader();
            while (exReader.Read())
                AddCandidate(pool, exReader, bm25: -50.0);
        }

        // 2. Broader FTS5 pool + deterministic re-ranking.
        int poolLimit = Math.Clamp(limit * 15, 80, 300);
        using (var cmd = db.CreateCommand())
        {
            string ftsFilter = filterType switch
            {
                "operator_reference" => " AND source LIKE 'docs/reference/operators/%'",
                "manual" => " AND source LIKE 'docs/manuals/%'",
                "example" => " AND source LIKE 'examples/%'",
                "reference" => " AND source LIKE 'docs/reference/%' AND source NOT LIKE 'docs/reference/operators/%'",
                _ => ""
            };
            cmd.CommandText = $"""
                SELECT id,version,source,title,snippet(knowledge,4,'[',']',' … ',28),body,hash,
                       bm25(knowledge,0,0,0,12,1,0)
                FROM knowledge
                WHERE knowledge MATCH $query{ftsFilter}
                ORDER BY bm25(knowledge,0,0,0,12,1,0), id
                LIMIT $poolLimit
                """;
            cmd.Parameters.AddWithValue("$query", string.Join(" OR ", uniqueTerms.Select(word => $"\"{word}\"")));
            cmd.Parameters.AddWithValue("$poolLimit", poolLimit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                AddCandidate(pool, reader, reader.GetDouble(7));
        }

        var checkTerms = rawWords
            .Select(w => NormalizeOperatorName(w))
            .Where(w => w.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (!string.IsNullOrWhiteSpace(normOp))
            checkTerms = checkTerms.Append(normOp).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        string trimmedQuery = (query ?? "").Trim();

        int MatchTier(SearchCandidate c)
        {
            string t = c.Title;
            if (!string.IsNullOrEmpty(normOp) &&
                (t.Equals(normOp, StringComparison.OrdinalIgnoreCase) || t.Equals(normOp + " → main", StringComparison.OrdinalIgnoreCase)))
                return 0;
            if (t.Equals(trimmedQuery, StringComparison.OrdinalIgnoreCase) || t.Equals(trimmedQuery + " → main", StringComparison.OrdinalIgnoreCase))
                return 0;
            foreach (string tok in exactCandidates)
            {
                if (t.Equals(tok, StringComparison.OrdinalIgnoreCase) || t.Equals(tok + " → main", StringComparison.OrdinalIgnoreCase))
                    return 0;
            }
            if (!string.IsNullOrEmpty(normOp) && t.StartsWith(normOp + "_", StringComparison.OrdinalIgnoreCase))
                return 1;
            foreach (string tok in exactCandidates)
            {
                if (t.StartsWith(tok + "_", StringComparison.OrdinalIgnoreCase) ||
                    t.StartsWith(tok + " → ", StringComparison.OrdinalIgnoreCase))
                    return 1;
            }
            foreach (string tok in checkTerms)
            {
                if (t.Contains(tok, StringComparison.OrdinalIgnoreCase))
                    return 2;
            }
            return 3;
        }

        int TermCoverage(SearchCandidate c)
        {
            int hits = 0;
            foreach (string term in checkTerms)
            {
                if (c.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    c.Body.Contains(term, StringComparison.OrdinalIgnoreCase))
                    hits++;
            }
            return hits;
        }

        var ranked = pool.Values
            .Where(c => filterType == "all" || c.SourceType == filterType)
            .Select(c => new
            {
                Candidate = c,
                Tier = MatchTier(c),
                SourcePri = SourcePriority(c.SourceType),
                Coverage = TermCoverage(c)
            })
            .OrderBy(x => x.Tier)
            .ThenBy(x => x.SourcePri)
            .ThenByDescending(x => x.Coverage)
            .ThenBy(x => x.Candidate.Bm25)
            .ThenBy(x => x.Candidate.Title.Length)
            .ThenBy(x => x.Candidate.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(x => new
            {
                id = x.Candidate.Id,
                version = x.Candidate.Version,
                location = x.Candidate.Location,
                source_type = x.Candidate.SourceType,
                title = x.Candidate.Title,
                excerpt = x.Candidate.Excerpt,
                sha256 = x.Candidate.Hash
            })
            .ToArray();

        return new { matches = ranked };
    }

    static void AddCandidate(Dictionary<string, SearchCandidate> pool, Microsoft.Data.Sqlite.SqliteDataReader reader, double bm25)
    {
        string id = reader.GetString(0);
        if (pool.ContainsKey(id)) return;
        string source = reader.GetString(2);
        pool[id] = new SearchCandidate(
            Id: id,
            Version: reader.GetString(1),
            Location: source,
            SourceType: ClassifySourceType(source),
            Title: reader.GetString(3),
            Excerpt: reader.GetString(4),
            Body: reader.GetString(5),
            Hash: reader.GetString(6),
            Bm25: bm25);
    }

    sealed record SearchCandidate(string Id, string Version, string Location, string SourceType,
        string Title, string Excerpt, string Body, string Hash, double Bm25);

    public async Task<object> Read(string id, int offset, int count, CancellationToken cancellation)
    {
        if (offset < 0 || count is < 1 or > 240)
            throw new PluginException("invalid_range", "Use a nonnegative offset and 1–240 lines.");
        if (id is "halcon-development" or "halcon-execution")
        {
            string file = Path.Combine(AppContext.BaseDirectory, "guide", id + ".md");
            string[] guide = await File.ReadAllLinesAsync(file, cancellation);
            string[] slice = guide.Skip(offset).Take(count).ToArray();
            bool more = offset + slice.Length < guide.Length;
            return new
            {
                id,
                version = typeof(Knowledge).Assembly.GetName().Version?.ToString(3),
                location = "plugin/guide/" + id + ".md",
                source_type = "guide",
                title = id,
                offset,
                count = slice.Length,
                requested_count = count,
                total_lines = guide.Length,
                has_more = more,
                next_offset = more ? (int?)(offset + slice.Length) : null,
                content = string.Join('\n', slice),
                sha256 = Contract.Hash(file)
            };
        }
        await EnsureIndex(cancellation);
        using var db = store.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT version,source,title,body,hash FROM knowledge WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new PluginException("not_found", "Use a knowledge result ID returned by search.");
        string source = row.GetString(1);
        string[] lines = row.GetString(3).Split('\n');
        string[] bodySlice = lines.Skip(offset).Take(count).ToArray();
        bool hasMore = offset + bodySlice.Length < lines.Length;
        return new
        {
            id,
            version = row.GetString(0),
            location = source,
            source_type = ClassifySourceType(source),
            title = row.GetString(2),
            offset,
            count = bodySlice.Length,
            requested_count = count,
            total_lines = lines.Length,
            has_more = hasMore,
            next_offset = hasMore ? (int?)(offset + bodySlice.Length) : null,
            content = string.Join('\n', bodySlice),
            sha256 = row.GetString(4)
        };
    }

    internal async Task EnsureIndex(CancellationToken cancellation)
    {
        if (ready && documentCount > 0)
            return;
        await build.WaitAsync(cancellation);
        try
        {
            if (ready && documentCount > 0)
                return;
            var (_, docs, examples, version) = ResolveDocInstall();
            string stamp = $"{IndexVersion}|{version}|{docs}|{examples}|{Directory.Exists(examples)}";
            using var db = store.Open();
            using var transaction = db.BeginTransaction();
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT value FROM settings WHERE name='knowledge'";
            if (command.ExecuteScalar() as string != stamp)
            {
                command.CommandText = "DELETE FROM knowledge";
                command.ExecuteNonQuery();
                command.CommandText = "INSERT INTO knowledge (id,version,source,title,body,hash) VALUES ($id,$version,$source,$title,$body,$hash)";
                var id = command.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
                command.Parameters.AddWithValue("$version", version);
                var source = command.Parameters.Add("$source", Microsoft.Data.Sqlite.SqliteType.Text);
                var title = command.Parameters.Add("$title", Microsoft.Data.Sqlite.SqliteType.Text);
                var body = command.Parameters.Add("$body", Microsoft.Data.Sqlite.SqliteType.Text);
                var hash = command.Parameters.Add("$hash", Microsoft.Data.Sqlite.SqliteType.Text);

                foreach (var item in Documents(docs, examples))
                {
                    cancellation.ThrowIfCancellationRequested();
                    id.Value = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(item.Location)))[..24];
                    source.Value = item.Location;
                    title.Value = item.Title;
                    body.Value = item.Body;
                    hash.Value = item.Hash;
                    command.ExecuteNonQuery();
                }

                command.Parameters.Clear();
                command.CommandText = "INSERT OR REPLACE INTO settings(name,value) VALUES ('knowledge',$stamp)";
                command.Parameters.AddWithValue("$stamp", stamp);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            using var countCmd = db.CreateCommand();
            countCmd.CommandText = "SELECT COUNT(*) FROM knowledge";
            documentCount = Convert.ToInt32(countCmd.ExecuteScalar() ?? 0);
            indexError = null;
            ready = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            indexError = ex.Message;
            throw;
        }
        finally { build.Release(); }
    }

    static IEnumerable<(string Location, string Title, string Body, string Hash)> Documents(string docs, string examples)
    {
        foreach (string file in Directory.EnumerateFiles(docs, "*.html", SearchOption.AllDirectories))
        {
            string html = File.ReadAllText(file);
            int material = html.IndexOf("<h1", StringComparison.OrdinalIgnoreCase);
            if (material >= 0)
                html = html[material..];
            html = HtmlScriptRegex().Replace(html, "");
            html = HtmlLineRegex().Replace(html, "\n");
            html = HtmlTagRegex().Replace(html, " ");
            html = WebUtility.HtmlDecode(html);
            string title = Path.GetFileNameWithoutExtension(file);
            string body = string.Join('\n', html.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
            if (body.Length > 100)
                yield return ("docs/" + Path.GetRelativePath(docs, file).Replace('\\', '/'), title, body, Contract.Hash(file));
        }

        if (string.IsNullOrWhiteSpace(examples) || !Directory.Exists(examples))
            yield break;
        foreach (string file in Directory.EnumerateFiles(examples, "*.hdev", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(examples, "*.hdvp", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(examples, "*.hscript", SearchOption.AllDirectories)))
        {
            string location = "examples/" + Path.GetRelativePath(examples, file).Replace('\\', '/');
            string hash = Contract.Hash(file);
            if (file.EndsWith(".hscript", StringComparison.OrdinalIgnoreCase))
            {
                yield return (location, Path.GetFileName(file), File.ReadAllText(file), hash);
                continue;
            }
            XDocument document;
            try { document = XDocument.Load(file); }
            catch (System.Xml.XmlException) { continue; }
            foreach (var procedure in document.Descendants("procedure"))
            {
                string name = (string?)procedure.Attribute("name") ?? "main";
                var code = procedure.Element("body")?.Elements().Select(line => line.Value) ?? [];
                var description = procedure.Element("docu")?.Descendants().Where(node => !node.HasElements)
                    .Select(node => node.Value) ?? [];
                yield return (location + "#" + name, Path.GetFileName(file) + " → " + name,
                    string.Join('\n', description.Concat(code)), hash);
            }
        }
    }

    [GeneratedRegex(@"[\p{L}\p{N}_]+")]
    private static partial Regex TermRegex();
    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlScriptRegex();
    [GeneratedRegex(@"</(?:h[1-6]|p|li|tr|pre|div)>|<br[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlLineRegex();
    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();
    [GeneratedRegex(@"([a-z0-9])([A-Z])")]
    private static partial Regex PascalSplit1Regex();
    [GeneratedRegex(@"([A-Z]+)([A-Z][a-z])")]
    private static partial Regex PascalSplit2Regex();
}
