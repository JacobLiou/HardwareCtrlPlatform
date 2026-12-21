using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Station.Workflow;

namespace Station.Session.Tests;

public sealed class SessionHistoryStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"hcp-history-{Guid.NewGuid():N}");

    private JsonSessionStore CreateStore() =>
        new(Options.Create(new SessionOptions { RootDirectory = _root }));

    private SessionRecord NewRecord(DateTimeOffset startedUtc, string result = nameof(WorkflowRunResult.Completed)) =>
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
                new("measure", "Passed", 1, 2, startedUtc, 8, null)
            });

    [Fact]
    public async Task ListAsync_merges_pending_and_uploaded_newest_first()
    {
        var store = CreateStore();
        var oldest = NewRecord(DateTimeOffset.UtcNow.AddHours(-2));
        var middle = NewRecord(DateTimeOffset.UtcNow.AddHours(-1));
        var newest = NewRecord(DateTimeOffset.UtcNow);
        await store.SaveAsync(oldest);
        await store.SaveAsync(middle);
        await store.SaveAsync(newest);
        await store.TryMarkUploadedAsync(middle.SessionId);

        var history = await store.ListAsync(new SessionHistoryQuery());

        Assert.Equal(new[] { newest.SessionId, middle.SessionId, oldest.SessionId }, history.Select(s => s.SessionId));
        Assert.Equal(SessionFileState.Uploaded, history[1].FileState);
        Assert.Equal(SessionFileState.Pending, history[2].FileState);
    }

    [Fact]
    public async Task ListAsync_projects_summary_fields()
    {
        var store = CreateStore();
        var record = NewRecord(DateTimeOffset.UtcNow, nameof(WorkflowRunResult.Faulted));
        await store.SaveAsync(record);

        var summary = Assert.Single(await store.ListAsync(new SessionHistoryQuery()));

        Assert.Equal(record.SessionId, summary.SessionId);
        Assert.Equal("ST-01", summary.StationId);
        Assert.Equal("op-01", summary.OperatorId);
        Assert.Equal("recipe-a", summary.RecipeName);
        Assert.Equal("boom", summary.FaultReason);
        Assert.Equal(2, summary.StepCount);
        Assert.Equal(2, summary.Duration.TotalSeconds, precision: 0);
        Assert.Contains("pending", summary.FilePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListAsync_respects_max_count()
    {
        var store = CreateStore();
        for (var i = 0; i < 5; i++)
        {
            await store.SaveAsync(NewRecord(DateTimeOffset.UtcNow.AddMinutes(-i)));
        }

        var history = await store.ListAsync(new SessionHistoryQuery { MaxCount = 3 });

        Assert.Equal(3, history.Count);
    }

    [Fact]
    public async Task ListAsync_skips_corrupt_files_without_throwing()
    {
        var store = CreateStore();
        var good = NewRecord(DateTimeOffset.UtcNow);
        await store.SaveAsync(good);
        Directory.CreateDirectory(Path.Combine(_root, "uploaded"));
        await File.WriteAllTextAsync(
            Path.Combine(_root, "uploaded", $"{Guid.NewGuid()}.json"),
            "{ not valid json");

        var history = await store.ListAsync(new SessionHistoryQuery());

        var summary = Assert.Single(history);
        Assert.Equal(good.SessionId, summary.SessionId);
    }

    [Fact]
    public async Task ListAsync_returns_empty_when_root_missing()
    {
        var store = CreateStore();

        Assert.Empty(await store.ListAsync(new SessionHistoryQuery()));
    }

    [Fact]
    public async Task TryGetAsync_returns_full_record_from_pending_and_uploaded()
    {
        var store = CreateStore();
        var pending = NewRecord(DateTimeOffset.UtcNow.AddMinutes(-1));
        var uploaded = NewRecord(DateTimeOffset.UtcNow);
        await store.SaveAsync(pending);
        await store.SaveAsync(uploaded);
        await store.TryMarkUploadedAsync(uploaded.SessionId);

        var fromPending = await store.TryGetAsync(pending.SessionId);
        var fromUploaded = await store.TryGetAsync(uploaded.SessionId);

        Assert.NotNull(fromPending);
        Assert.Equal(pending.SessionId, fromPending!.SessionId);
        Assert.Equal(2, fromPending.Steps.Count);
        Assert.Equal("init", fromPending.Steps[0].Name);
        Assert.NotNull(fromUploaded);
        Assert.Equal(uploaded.SessionId, fromUploaded!.SessionId);
    }

    [Fact]
    public async Task TryGetAsync_returns_null_for_unknown_session()
    {
        var store = CreateStore();

        Assert.Null(await store.TryGetAsync(Guid.NewGuid()));
    }

    [Fact]
    public void AddStationSession_shares_one_store_instance_across_both_interfaces()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Session:RootDirectory"] = Path.Combine(Path.GetTempPath(), $"hcp-di-{Guid.NewGuid():N}")
            })
            .Build();

        var services = new ServiceCollection()
            .AddStationSession(configuration)
            .BuildServiceProvider();

        var store = services.GetRequiredService<ISessionStore>();
        var history = services.GetRequiredService<ISessionHistoryStore>();

        Assert.Same(store, history);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
