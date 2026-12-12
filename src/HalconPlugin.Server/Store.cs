using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace HalconPlugin;

public sealed class Store
{
    readonly string connectionString;
    public string Root { get; }

    public Store()
    {
        SQLitePCL.Batteries_V2.Init();
        Root = Path.GetFullPath(Environment.GetEnvironmentVariable("HALCON_PLUGIN_DATA") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HalconPlugin"));
        Directory.CreateDirectory(Root);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Root, "state.sqlite"),
            DefaultTimeout = 15
        }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA busy_timeout=15000;
            CREATE TABLE IF NOT EXISTS objects (
                session TEXT NOT NULL, kind TEXT NOT NULL, id TEXT NOT NULL, json TEXT NOT NULL,
                PRIMARY KEY(session,kind,id));
            CREATE VIRTUAL TABLE IF NOT EXISTS knowledge USING fts5(
                id UNINDEXED, version UNINDEXED, source UNINDEXED, title, body, hash UNINDEXED,
                tokenize='unicode61');
            CREATE VIRTUAL TABLE IF NOT EXISTS solution_guides USING fts5(
                id UNINDEXED, version UNINDEXED, guide UNINDEXED, page UNINDEXED, title, body, hash UNINDEXED,
                tokenize='unicode61');
            CREATE TABLE IF NOT EXISTS settings (name TEXT PRIMARY KEY, value TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
    }

    internal SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        db.Open();
        using var pragma = db.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout=15000;";
        pragma.ExecuteNonQuery();
        return db;
    }

    public string Workspace(string session) => Path.Combine(Root, "sessions", Id(session));
    public string ImageDirectory(string session, string image) => Path.Combine(Workspace(session), "images", Id(image));
    public string RunDirectory(string session, string run) => Path.Combine(Workspace(session), "runs", Id(run));

    public static string Id(string id) => Guid.TryParseExact(id, "N", out _) ? id :
        throw new PluginException("not_found", "The requested ID does not exist.");

    public T? Get<T>(string session, string kind, string id)
    {
        using var db = Open();
        using var cmd = Query(db, "SELECT json FROM objects WHERE session=$session AND kind=$kind AND id=$id", session, kind, id);
        return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json, Contract.Json) : default;
    }

    public T[] List<T>(string session, string kind)
    {
        using var db = Open();
        using var cmd = Query(db, "SELECT json FROM objects WHERE session=$session AND kind=$kind ORDER BY rowid", session, kind);
        using var reader = cmd.ExecuteReader();
        List<T> values = [];
        while (reader.Read())
            values.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Contract.Json)!);
        return values.ToArray();
    }

    public T? Latest<T>(string kind)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM objects WHERE kind=$kind ORDER BY rowid DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$kind", kind);
        return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json, Contract.Json) : default;
    }

    public T[] ListAll<T>(string kind, int limit = 20)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM objects WHERE kind=$kind ORDER BY rowid DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$kind", kind);
        cmd.Parameters.AddWithValue("$limit", limit);
        using var reader = cmd.ExecuteReader();
        List<T> values = [];
        while (reader.Read())
            values.Add(JsonSerializer.Deserialize<T>(reader.GetString(0), Contract.Json)!);
        return values.ToArray();
    }

    public void Put<T>(string session, string kind, string id, T value) => PutMany(session, kind, [(id, value)]);

    public void PutObjects(string session, IEnumerable<(string Kind, string Id, object Value)> values)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        foreach (var (kind, id, value) in values)
        {
            using var cmd = Query(db, """
                INSERT INTO objects(session,kind,id,json) VALUES ($session,$kind,$id,$json)
                ON CONFLICT(session,kind,id) DO UPDATE SET json=excluded.json
                """, session, kind, id);
            cmd.Transaction = transaction;
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(value, value.GetType(), Contract.Json));
            cmd.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public void PutMany<T>(string session, string kind, IEnumerable<(string Id, T Value)> values)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        foreach (var (id, value) in values)
        {
            using var cmd = Query(db, """
                INSERT INTO objects(session,kind,id,json) VALUES ($session,$kind,$id,$json)
                ON CONFLICT(session,kind,id) DO UPDATE SET json=excluded.json
                """, session, kind, id);
            cmd.Transaction = transaction;
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(value, Contract.Json));
            cmd.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    static SqliteCommand Query(SqliteConnection db, string sql, string session, string kind, string? id = null)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$session", Id(session));
        cmd.Parameters.AddWithValue("$kind", kind);
        if (id is not null)
            cmd.Parameters.AddWithValue("$id", Id(id));
        return cmd;
    }
}
