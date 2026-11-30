using System.Text.Json;
using Microsoft.Data.Sqlite;
using PostDesk.Core.Models;
using PostDesk.Core.Storage;
using Xunit;

namespace PostDesk.Tests;

public sealed class PostDeskStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"postdesk-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void DeleteCollection_RemovesPersistedCollectionAcrossReopen()
    {
        var store = new PostDeskStore(_dbPath);
        var col = new ApiCollection { Name = "Sample API" };
        col.Requests.Add(new RequestDefinition { Name = "Ping", Url = "https://example.test/ping" });
        store.SaveCollection(col);
        Assert.Single(store.LoadCollections());

        store.DeleteCollection(col.Id);

        var reopened = new PostDeskStore(_dbPath);
        Assert.Empty(reopened.LoadCollections());
    }

    [Fact]
    public void DeleteEnvironment_RemovesPersistedEnvironmentAcrossReopen()
    {
        var store = new PostDeskStore(_dbPath);
        var env = new VariableEnvironment
        {
            Name = "Staging",
            Values = [new KeyValueItem { Key = "baseUrl", Value = "https://staging.test" }]
        };
        store.SaveEnvironment(env);
        Assert.Single(store.LoadEnvironments());

        store.DeleteEnvironment(env.Id);

        var reopened = new PostDeskStore(_dbPath);
        Assert.Empty(reopened.LoadEnvironments());
    }

    [Fact]
    public void DeleteWorkspace_RemovesOnlyItsCollectionsAndDoesNotRecreateWorkspace()
    {
        var store = new PostDeskStore(_dbPath);
        store.SaveWorkspace("logistics", "Logistics", "");
        store.SaveWorkspace("personal", "Personal", "");
        store.SaveWorkspace("team", "Team", "Shared API");
        var keep = new ApiCollection { Name = "Keep" };
        var remove = new ApiCollection { Name = "Remove" };
        store.SaveCollection(keep, "team");
        store.SaveCollection(remove, "logistics");
        keep.Name = "Updated";
        store.SaveCollection(keep);

        store.DeleteWorkspace("logistics");

        var reopened = new PostDeskStore(_dbPath);
        Assert.Equal(new[] { "personal", "team" }, reopened.LoadWorkspaces().Select(workspace => workspace.Id));
        Assert.Contains(("team", "Team", "Shared API"), reopened.LoadWorkspaces());
        Assert.Equal(keep.Id, Assert.Single(reopened.LoadCollections("team")).Id);
        Assert.Equal("Updated", Assert.Single(reopened.LoadCollections()).Name);
        Assert.Empty(reopened.LoadCollections("logistics"));
    }

    [Fact]
    public void ExistingDatabase_AssignsLegacyCollectionsToLogistics()
    {
        var collection = new ApiCollection { Name = "Legacy API" };
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE collections (id TEXT PRIMARY KEY, name TEXT NOT NULL, payload TEXT NOT NULL, updated_at TEXT NOT NULL);
                INSERT INTO collections VALUES ($id, $name, $payload, '');
                """;
            command.Parameters.AddWithValue("$id", collection.Id);
            command.Parameters.AddWithValue("$name", collection.Name);
            command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(collection, PostDeskJsonContext.Default.ApiCollection));
            command.ExecuteNonQuery();
        }

        var migrated = new PostDeskStore(_dbPath);
        Assert.Equal(collection.Id, Assert.Single(migrated.LoadCollections("logistics")).Id);
        Assert.Empty(migrated.LoadCollections("personal"));
    }

    [Fact]
    public void Settings_PersistWorkspaceInitializedFlag()
    {
        var store = new PostDeskStore(_dbPath);
        Assert.Null(store.GetSetting("workspace_initialized"));

        store.SetSetting("workspace_initialized", "1");

        var reopened = new PostDeskStore(_dbPath);
        Assert.Equal("1", reopened.GetSetting("workspace_initialized"));
    }

    [Fact]
    public void Session_PersistsUnsavedScratchTabsAndActiveIndex()
    {
        var store = new PostDeskStore(_dbPath);
        var scratch = new RequestDefinition
        {
            Name = "Unsaved Scratch",
            Method = "POST",
            Url = "https://api.example.test/v1/orders?dryRun=true",
            Headers = [new KeyValueItem { Key = "X-Trace", Value = "abc123" }],
            Body = new RequestBodyConfig { Mode = BodyMode.Raw, RawLanguage = RawBodyLanguage.Json, Raw = "{\"qty\":2}" }
        };
        store.SaveSession(new WorkspaceSession
        {
            ActiveTabIndex = 0,
            SelectedEnvironmentId = "env-staging",
            OpenTabs =
            [
                new PersistedTabEntry
                {
                    Request = scratch,
                    Breadcrumb = "Unsaved",
                    IsDirty = true
                }
            ]
        });

        var reopened = new PostDeskStore(_dbPath);
        var loaded = reopened.LoadSession();
        Assert.NotNull(loaded);
        Assert.Equal(0, loaded.ActiveTabIndex);
        Assert.Equal("env-staging", loaded.SelectedEnvironmentId);
        Assert.Single(loaded.OpenTabs);
        Assert.True(loaded.OpenTabs[0].IsDirty);
        Assert.Equal("POST", loaded.OpenTabs[0].Request.Method);
        Assert.Equal("https://api.example.test/v1/orders?dryRun=true", loaded.OpenTabs[0].Request.Url);
        Assert.Equal("{\"qty\":2}", loaded.OpenTabs[0].Request.Body.Raw);
    }

    [Fact]
    public void History_PersistsOrdersDeletesAndClearsAcrossReopen()
    {
        var store = new PostDeskStore(_dbPath);
        var older = new HistoryEntry
        {
            Request = new RequestDefinition { Method = "GET", Url = "https://www.baidu.com" },
            StatusCode = 200,
            ExecutedAt = DateTimeOffset.UtcNow.AddMinutes(-5)
        };
        var newer = new HistoryEntry
        {
            Request = new RequestDefinition { Method = "POST", Url = "https://api.example.test/orders" },
            StatusCode = 201,
            ExecutedAt = DateTimeOffset.UtcNow
        };
        var expired = new HistoryEntry
        {
            Request = new RequestDefinition { Method = "GET", Url = "https://expired.example.test" },
            StatusCode = 200,
            ExecutedAt = DateTimeOffset.UtcNow.AddDays(-45)
        };

        store.SaveHistoryEntry(older);
        store.SaveHistoryEntry(newer);
        store.SaveHistoryEntry(expired);

        var reopened = new PostDeskStore(_dbPath);
        var loaded = reopened.LoadHistory(retentionDays: 30);
        Assert.Equal(2, loaded.Count);
        Assert.Equal("https://api.example.test/orders", loaded[0].Request.Url);
        Assert.Equal("https://www.baidu.com", loaded[1].Request.Url);

        reopened.DeleteHistoryEntry(newer.Id);
        Assert.Single(reopened.LoadHistory(retentionDays: 30));

        reopened.ClearHistory();
        Assert.Empty(reopened.LoadHistory(retentionDays: 30));
    }

    public void Dispose()
    {
        try { File.Delete(_dbPath); } catch { }
    }
}
