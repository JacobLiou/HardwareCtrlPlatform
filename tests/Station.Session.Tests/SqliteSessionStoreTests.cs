using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Station.Workflow;

namespace Station.Session.Tests;

public sealed class SqliteSessionStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"hcp-sqlite-{Guid.NewGuid():N}");
    private readonly List<IDisposable> _disposables = new();

    private SqliteSessionStore CreateStore()
    {
        var store = new SqliteSessionStore(Options.Create(new SessionOptions
        {
            Store = "Sqlite",
            DatabasePath = Path.Combine(_root, "sessions.db")
        }));
        _disposables.Add(store);
        return store;
    }

    private SessionRecord NewRecord(
        DateTimeOffset startedUtc,
        string result = nameof(WorkflowRunResult.Completed),
        IReadOnlyDictionary<string, object?>? measurements = null) =>
        new(
            Guid.NewGuid(),
            "ST-01",
            "op-01",
            "recipe-a",
            "1.0",
            startedUtc,
            startedUtc.AddSeconds(2),
            result,
            result == nameof(WorkflowRunResult.Faulted) ? "boom" : null,
            new List<SessionStepRecord>
            {
                new("init", "Passed", 1, 1, startedUtc, 12, null),
                new("measure", "Passed", 1, 2, startedUtc, 8, "sensor timeout on retry")
            },
            measurements);

    [Fact]
    public async Task Save_persists_a_pending_row_visible_on_all_surfaces()
    {
        var store = CreateStore();
        var record = NewRecord(DateTimeOffset.UtcNow);

        await store.SaveAsync(record);

        var pending = Assert.Single(await store.ListPendingAsync());
        Assert.Equal(record.SessionId, pending.SessionId);
        Assert.EndsWith("sessions.db", pending.FilePath, StringComparison.OrdinalIgnoreCase);

        var history = Assert.Single(await store.ListAsync(new SessionHistoryQuery()));
        Assert.Equal(record.SessionId, history.SessionId);
        Assert.Equal(SessionFileState.Pending, history.FileState);
        Assert.Equal(2, history.StepCount);
        Assert.Equal("recipe-a", history.RecipeName);

        var restored = await store.TryGetAsync(record.SessionId);
        Assert.NotNull(restored);
        Assert.Equal(2, restored!.Steps.Count);
        Assert.Equal("measure", restored.Steps[1].Name);
        Assert.Equal("sensor timeout on retry", restored.Steps[1].Error);
    }

    [Fact]
    public async Task Save_round_trips_measurements_and_utc_instants()
    {
        var store = CreateStore();
        var started = DateTimeOffset.UtcNow;
        var record = NewRecord(started, measurements: new Dictionary<string, object?> { ["PM-01.Power"] = -3.25 });

        await store.SaveAsync(record);

        var restored = await store.TryGetAsync(record.SessionId);
        Assert.NotNull(restored);
        Assert.Equal(started.UtcDateTime, restored!.StartedAtUtc.UtcDateTime, precision: TimeSpan.FromSeconds(1));
        var measurement = Assert.Single(restored.Measurements!);
        Assert.Equal("PM-01.Power", measurement.Key);
        Assert.Equal(-3.25, ((JsonElement)measurement.Value!).GetDouble());
    }

    [Fact]
    public async Task Pending_json_carries_the_same_content_as_the_json_store()
    {
        var sqliteStore = CreateStore();
        var jsonRoot = Path.Combine(_root, "json");
        var jsonStore = new JsonSessionStore(Options.Create(new SessionOptions { RootDirectory = jsonRoot }));
        var record = NewRecord(DateTimeOffset.UtcNow);

        await sqliteStore.SaveAsync(record);
        await jsonStore.SaveAsync(record);

        var fromSqlite = await sqliteStore.TryReadPendingAsync(record.SessionId);
        var fromJson = await jsonStore.TryReadPendingAsync(record.SessionId);
        Assert.NotNull(fromSqlite);
        Assert.NotNull(fromJson);

        var sqliteElement = JsonSerializer.Deserialize<JsonElement>(fromSqlite!);
        var jsonElement = JsonSerializer.Deserialize<JsonElement>(fromJson!);
        Assert.Equal(jsonElement.GetProperty("SessionId").GetString(), sqliteElement.GetProperty("SessionId").GetString());
        Assert.Equal(jsonElement.GetProperty("Result").GetString(), sqliteElement.GetProperty("Result").GetString());
        Assert.Equal(jsonElement.GetProperty("StationId").GetString(), sqliteElement.GetProperty("StationId").GetString());
        Assert.Equal(
            jsonElement.GetProperty("Steps").GetArrayLength(),
            sqliteElement.GetProperty("Steps").GetArrayLength());
        Assert.Equal(
            DateTimeOffset.Parse(jsonElement.GetProperty("StartedAtUtc").GetString()!).UtcDateTime,
            DateTimeOffset.Parse(sqliteElement.GetProperty("StartedAtUtc").GetString()!).UtcDateTime,
            precision: TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task MarkUploaded_flips_state_once_then_reports_false()
    {
        var store = CreateStore();
        var record = NewRecord(DateTimeOffset.UtcNow);
        await store.SaveAsync(record);

        Assert.True(await store.TryMarkUploadedAsync(record.SessionId));
        Assert.False(await store.TryMarkUploadedAsync(record.SessionId));

        Assert.Empty(await store.ListPendingAsync());
        Assert.Null(await store.TryReadPendingAsync(record.SessionId));

        var history = Assert.Single(await store.ListAsync(new SessionHistoryQuery()));
        Assert.Equal(SessionFileState.Uploaded, history.FileState);

        var restored = await store.TryGetAsync(record.SessionId);
        Assert.NotNull(restored);
    }

    [Fact]
    public async Task MarkUploaded_returns_false_for_unknown_session()
    {
        var store = CreateStore();

        Assert.False(await store.TryMarkUploadedAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ListAsync_orders_newest_first_and_respects_max_count()
    {
        var store = CreateStore();
        var oldest = NewRecord(DateTimeOffset.UtcNow.AddHours(-2));
        var middle = NewRecord(DateTimeOffset.UtcNow.AddHours(-1));
        var newest = NewRecord(DateTimeOffset.UtcNow);
        await store.SaveAsync(oldest);
        await store.SaveAsync(middle);
        await store.SaveAsync(newest);
        await store.TryMarkUploadedAsync(middle.SessionId);

        var all = await store.ListAsync(new SessionHistoryQuery());
        Assert.Equal(new[] { newest.SessionId, middle.SessionId, oldest.SessionId }, all.Select(s => s.SessionId));
        Assert.Equal(SessionFileState.Uploaded, all[1].FileState);

        var limited = await store.ListAsync(new SessionHistoryQuery { MaxCount = 2 });
        Assert.Equal(2, limited.Count);
        Assert.Equal(newest.SessionId, limited[0].SessionId);
    }

    [Fact]
    public async Task TryGetAsync_returns_null_for_unknown_session()
    {
        var store = CreateStore();

        Assert.Null(await store.TryGetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ImportPendingJson_imports_new_files_only_and_is_idempotent()
    {
        var store = CreateStore();
        var legacyDir = Path.Combine(_root, "legacy-pending");
        Directory.CreateDirectory(legacyDir);
        var first = NewRecord(DateTimeOffset.UtcNow.AddMinutes(-2));
        var second = NewRecord(DateTimeOffset.UtcNow.AddMinutes(-1));
        await File.WriteAllTextAsync(Path.Combine(legacyDir, $"{first.SessionId}.json"), JsonSerializer.Serialize(first));
        await File.WriteAllTextAsync(Path.Combine(legacyDir, $"{second.SessionId}.json"), JsonSerializer.Serialize(second));
        await File.WriteAllTextAsync(Path.Combine(legacyDir, $"{Guid.NewGuid()}.json"), "{ not valid json");

        Assert.Equal(2, await store.ImportPendingJsonAsync(legacyDir));
        Assert.Equal(2, (await store.ListPendingAsync()).Count);

        // Re-import: already-stored ids are skipped, the corrupt file still is.
        Assert.Equal(0, await store.ImportPendingJsonAsync(legacyDir));
        Assert.Equal(2, (await store.ListPendingAsync()).Count);

        // A legacy file whose session is already in the database (saved directly) is skipped too.
        var third = NewRecord(DateTimeOffset.UtcNow);
        await store.SaveAsync(third);
        await File.WriteAllTextAsync(
            Path.Combine(legacyDir, $"{third.SessionId}.json"), JsonSerializer.Serialize(third));
        Assert.Equal(0, await store.ImportPendingJsonAsync(legacyDir));
    }

    [Fact]
    public async Task ImportPendingJson_missing_directory_returns_zero()
    {
        var store = CreateStore();

        Assert.Equal(0, await store.ImportPendingJsonAsync(Path.Combine(_root, "does-not-exist")));
    }

    [Fact]
    public async Task LegacyPendingJsonImporter_runs_import_at_startup()
    {
        var store = CreateStore();
        var legacyDir = Path.Combine(_root, "legacy-startup");
        Directory.CreateDirectory(legacyDir);
        var record = NewRecord(DateTimeOffset.UtcNow);
        await File.WriteAllTextAsync(Path.Combine(legacyDir, $"{record.SessionId}.json"), JsonSerializer.Serialize(record));

        var options = Options.Create(new SessionOptions
        {
            Store = "Sqlite",
            DatabasePath = Path.Combine(_root, "sessions.db"),
            ImportPendingJsonFrom = legacyDir
        });
        var importer = new LegacyPendingJsonImporter(store, options);
        await importer.StartAsync(CancellationToken.None);

        var pending = await store.ListPendingAsync();
        Assert.Equal(record.SessionId, Assert.Single(pending).SessionId);
    }

    [Fact]
    public void AddStationSession_resolves_sqlite_store_shared_across_interfaces()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Session:Store"] = "Sqlite",
                ["Session:DatabasePath"] = Path.Combine(_root, "di-sessions.db")
            })
            .Build();

        using var provider = new ServiceCollection()
            .AddStationSession(configuration)
            .BuildServiceProvider();

        var store = provider.GetRequiredService<ISessionStore>();
        var history = provider.GetRequiredService<ISessionHistoryStore>();
        Assert.IsType<SqliteSessionStore>(store);
        Assert.Same(store, history);
    }

    [Fact]
    public void AddStationSession_unknown_store_fails_fast()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Session:Store"] = "CosmosDb" })
            .Build();

        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddStationSession(configuration));
    }

    [Fact]
    public void AddSessionUpload_selects_gateway_by_config_and_fails_fast_on_bad_values()
    {
        var httpConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Upload:Gateway"] = "Http",
                ["Upload:Http:Url"] = "http://mes.local/api/sessions"
            })
            .Build();
        using (var provider = new ServiceCollection().AddSessionUpload(httpConfig).BuildServiceProvider())
        {
            Assert.IsType<HttpUploadGateway>(provider.GetRequiredService<IUploadGateway>());
        }

        var fileConfig = new ConfigurationBuilder().Build();
        using (var provider = new ServiceCollection().AddSessionUpload(fileConfig).BuildServiceProvider())
        {
            Assert.IsType<FileUploadGateway>(provider.GetRequiredService<IUploadGateway>());
        }

        var badGateway = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Upload:Gateway"] = "Ftp" })
            .Build();
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddSessionUpload(badGateway));

        var httpWithoutUrl = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Upload:Gateway"] = "Http" })
            .Build();
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddSessionUpload(httpWithoutUrl));
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
