using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace HalconPlugin;

public sealed partial class Knowledge(Store store)
{
    readonly SemaphoreSlim build = new(1, 1);
    volatile bool ready;
    const string IndexVersion = "4";

    public async Task<object> Search(string query, int limit, CancellationToken cancellation)
    {
        if (limit is < 1 or > 30)
            throw new PluginException("invalid_limit", "Use a search limit between 1 and 30.");
        string[] words = TermRegex().Matches(query).Select(m => m.Value).Distinct().Take(12).ToArray();
        if (words.Length == 0)
            throw new PluginException("invalid_query", "Enter an operator, procedure name, or keywords.");
        await EnsureIndex(cancellation);
        using var db = store.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT id,version,source,title,snippet(knowledge,4,'[',']',' … ',28),hash
            FROM knowledge WHERE knowledge MATCH $query
            ORDER BY CASE WHEN title=$exact THEN 0 WHEN title=$exact || ' → main' THEN 0 WHEN title LIKE $exact || ' → %' THEN 1 ELSE 2 END,
                     bm25(knowledge,0,0,0,12,1,0),id LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$query", string.Join(" OR ", words.Select(word => $"\"{word}\"")));
        cmd.Parameters.AddWithValue("$exact", query.Trim());
        cmd.Parameters.AddWithValue("$limit", limit);
        using var reader = cmd.ExecuteReader();
        List<object> matches = [];
        while (reader.Read())
            matches.Add(new { id = reader.GetString(0), version = reader.GetString(1), location = reader.GetString(2),
                title = reader.GetString(3), excerpt = reader.GetString(4), sha256 = reader.GetString(5) });
        return new { matches };
    }

    public async Task<object> Read(string id, int offset, int count, CancellationToken cancellation)
    {
        if (offset < 0 || count is < 1 or > 240)
            throw new PluginException("invalid_range", "Use a nonnegative offset and 1–240 lines.");
        if (id is "halcon-development" or "halcon-execution")
        {
            string file = Path.Combine(AppContext.BaseDirectory, "guide", id + ".md");
            string[] guide = await File.ReadAllLinesAsync(file, cancellation);
            return new { id, version = typeof(Knowledge).Assembly.GetName().Version?.ToString(3), location = "plugin/guide/" + id + ".md",
                title = id, offset, total_lines = guide.Length,
                content = string.Join('\n', guide.Skip(offset).Take(count)), sha256 = Contract.Hash(file) };
        }
        await EnsureIndex(cancellation);
        using var db = store.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT version,source,title,body,hash FROM knowledge WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        using var row = cmd.ExecuteReader();
        if (!row.Read())
            throw new PluginException("not_found", "Use a knowledge result ID returned by search.");
        string[] lines = row.GetString(3).Split('\n');
        return new { id, version = row.GetString(0), location = row.GetString(1), title = row.GetString(2),
            offset, total_lines = lines.Length, content = string.Join('\n', lines.Skip(offset).Take(count)), sha256 = row.GetString(4) };
    }

    async Task EnsureIndex(CancellationToken cancellation)
    {
        if (ready)
            return;
        await build.WaitAsync(cancellation);
        try
        {
            if (ready)
                return;
            var install = new HalconInstallation();
            string docs = Path.Combine(install.Root, "doc_en_US", "html");
            if (!Directory.Exists(docs))
                throw new PluginException("knowledge_unavailable", "Install the HALCON English documentation.");
            string version = System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(install.NativeDirectory, "halcon.dll")).ProductVersion ??
                HalconInstallation.Release;
            string stamp = $"{IndexVersion}|{version}|{docs}|{install.Examples}|{Directory.Exists(install.Examples)}";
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

                foreach (var item in Documents(docs, install.Examples))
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
            ready = true;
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

        if (!Directory.Exists(examples))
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
}
