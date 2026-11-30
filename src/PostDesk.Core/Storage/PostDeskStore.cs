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
        using var transaction = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS workspaces (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                description TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS collections (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                payload TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                workspace_id TEXT NOT NULL DEFAULT 'logistics'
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
            CREATE TABLE IF NOT EXISTS history (
                id TEXT PRIMARY KEY,
                executed_at TEXT NOT NULL,
                payload TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_history_executed_at ON history(executed_at DESC);
            """;
        cmd.ExecuteNonQuery();

        // Collections in older databases were all loaded into the Logistics workspace.
        cmd.CommandText = "SELECT 1 FROM pragma_table_info('collections') WHERE name = 'workspace_id';";
        if (cmd.ExecuteScalar() is null)
        {
            cmd.CommandText = "ALTER TABLE collections ADD COLUMN workspace_id TEXT NOT NULL DEFAULT 'logistics';";
            cmd.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public void SaveWorkspace(string id, string name, string description)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO workspaces (id, name, description) VALUES ($id, $name, $description)
            ON CONFLICT(id) DO UPDATE SET name = excluded.name, description = excluded.description;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$description", description);
        cmd.ExecuteNonQuery();
    }

    public List<(string Id, string Name, string Description)> LoadWorkspaces()
    {
        var workspaces = new List<(string, string, string)>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, description FROM workspaces ORDER BY rowid;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            workspaces.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return workspaces;
    }

    public void DeleteWorkspace(string id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var transaction = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            DELETE FROM collections WHERE workspace_id = $id;
            DELETE FROM workspaces WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    public void SaveCollection(ApiCollection collection, string? workspaceId = null)
    {
        var json = JsonSerializer.Serialize(collection, PostDeskJsonContext.Default.ApiCollection);
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO collections (id, name, payload, updated_at, workspace_id)
            VALUES ($id, $name, $payload, $updated, COALESCE($workspace, 'logistics'))
            ON CONFLICT(id) DO UPDATE SET name = excluded.name, payload = excluded.payload,
                updated_at = excluded.updated_at, workspace_id = COALESCE($workspace, collections.workspace_id);
            """;
        cmd.Parameters.AddWithValue("$id", collection.Id);
        cmd.Parameters.AddWithValue("$name", collection.Name);
        cmd.Parameters.AddWithValue("$payload", json);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$workspace", (object?)workspaceId ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public List<ApiCollection> LoadCollections(string? workspaceId = null)
    {
        var list = new List<ApiCollection>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM collections WHERE $workspace IS NULL OR workspace_id = $workspace ORDER BY name COLLATE NOCASE;";
        cmd.Parameters.AddWithValue("$workspace", (object?)workspaceId ?? DBNull.Value);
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

    public void SaveHistoryEntry(HistoryEntry entry)
    {
        var json = JsonSerializer.Serialize(entry, PostDeskJsonContext.Default.HistoryEntry);
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO history (id, executed_at, payload)
            VALUES ($id, $executedAt, $payload)
            ON CONFLICT(id) DO UPDATE SET executed_at = excluded.executed_at, payload = excluded.payload;
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$executedAt", entry.ExecutedAt.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("$payload", json);
        cmd.ExecuteNonQuery();
    }

    public List<HistoryEntry> LoadHistory(int retentionDays = 30, int limit = 200)
    {
        var list = new List<HistoryEntry>();
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        if (retentionDays > 0)
        {
            using var prune = conn.CreateCommand();
            prune.CommandText = "DELETE FROM history WHERE executed_at < $cutoff;";
            prune.Parameters.AddWithValue("$cutoff", DateTimeOffset.UtcNow.AddDays(-retentionDays).ToString("O"));
            prune.ExecuteNonQuery();
        }
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM history ORDER BY executed_at DESC LIMIT $limit;";
        cmd.Parameters.AddWithValue("$limit", limit);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var entry = JsonSerializer.Deserialize(reader.GetString(0), PostDeskJsonContext.Default.HistoryEntry);
            if (entry is not null) list.Add(entry);
        }
        return list;
    }

    public void DeleteHistoryEntry(string id)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM history WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void ClearHistory()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM history;";
        cmd.ExecuteNonQuery();
    }
}
