using System.Text.Json;
using Microsoft.Data.Sqlite;
using PostDesk.Core.Models;

namespace PostDesk.Core.Storage;

/// <summary>
/// 本地优先 SQLite 存储（完全兼容 NativeAOT，使用 PostDeskJsonContext 零反射序列化）。
/// </summary>
public sealed class PostDeskStore
{
    private readonly string _connectionString;

    public PostDeskStore(string dbPath)
    {
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS collections (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                payload TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS environments (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                payload TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS kv_settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    public void SaveCollection(ApiCollection collection)
    {
        var json = JsonSerializer.Serialize(collection, PostDeskJsonContext.Default.ApiCollection);
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO collections (id, name, payload, updated_at)
            VALUES ($id, $name, $payload, $updated)
            ON CONFLICT(id) DO UPDATE SET name = excluded.name, payload = excluded.payload, updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", collection.Id);
        cmd.Parameters.AddWithValue("$name", collection.Name);
        cmd.Parameters.AddWithValue("$payload", json);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public List<ApiCollection> LoadCollections()
    {
        var list = new List<ApiCollection>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM collections ORDER BY name COLLATE NOCASE;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var col = JsonSerializer.Deserialize(reader.GetString(0), PostDeskJsonContext.Default.ApiCollection);
            if (col is not null) list.Add(col);
        }
        return list;
    }

    public void DeleteCollection(string id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM collections WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void SaveEnvironment(VariableEnvironment env)
    {
        var json = JsonSerializer.Serialize(env, PostDeskJsonContext.Default.VariableEnvironment);
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO environments (id, name, payload, updated_at)
            VALUES ($id, $name, $payload, $updated)
            ON CONFLICT(id) DO UPDATE SET name = excluded.name, payload = excluded.payload, updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", env.Id);
        cmd.Parameters.AddWithValue("$name", env.Name);
        cmd.Parameters.AddWithValue("$payload", json);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public List<VariableEnvironment> LoadEnvironments()
    {
        var list = new List<VariableEnvironment>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM environments ORDER BY name COLLATE NOCASE;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var env = JsonSerializer.Deserialize(reader.GetString(0), PostDeskJsonContext.Default.VariableEnvironment);
            if (env is not null) list.Add(env);
        }
        return list;
    }

    public void DeleteEnvironment(string id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM environments WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void SaveGlobals(List<KeyValueItem> globals)
    {
        var json = JsonSerializer.Serialize(globals, PostDeskJsonContext.Default.ListKeyValueItem);
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO kv_settings (key, value) VALUES ('globals', $val)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$val", json);
        cmd.ExecuteNonQuery();
    }

    public List<KeyValueItem> LoadGlobals()
    {
        var raw = GetSetting("globals");
        if (string.IsNullOrEmpty(raw)) return [];
        return JsonSerializer.Deserialize(raw, PostDeskJsonContext.Default.ListKeyValueItem) ?? [];
    }

    public void SetSetting(string key, string value)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO kv_settings (key, value) VALUES ($key, $val)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$val", value);
        cmd.ExecuteNonQuery();
    }

    public string? GetSetting(string key)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM kv_settings WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SaveSession(WorkspaceSession session)
    {
        var json = JsonSerializer.Serialize(session, PostDeskJsonContext.Default.WorkspaceSession);
        SetSetting("session", json);
    }

    public WorkspaceSession? LoadSession()
    {
        var raw = GetSetting("session");
        if (string.IsNullOrEmpty(raw)) return null;
        return JsonSerializer.Deserialize(raw, PostDeskJsonContext.Default.WorkspaceSession);
    }
}
