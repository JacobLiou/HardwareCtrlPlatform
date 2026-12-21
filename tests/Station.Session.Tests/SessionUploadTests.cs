using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Station.Workflow;

namespace Station.Session.Tests;

/// <summary>Test double: fails the first <see cref="FailFirst"/> calls, then succeeds.</summary>
internal sealed class FlakyGateway : IUploadGateway
{
    public int Calls { get; private set; }

    public int FailFirst { get; set; }

    public string Name => "Flaky";

    public List<SessionUploadPayload> Received { get; } = [];

    public Task<UploadResult> UploadAsync(SessionUploadPayload payload, CancellationToken cancellationToken = default)
    {
        Calls++;
        Received.Add(payload);
        return Task.FromResult(Calls <= FailFirst
            ? UploadResult.Fail("simulated outage")
            : UploadResult.Ok());
    }
}

internal sealed class SlowGateway : IUploadGateway
{
    public string Name => "Slow";

    public async Task<UploadResult> UploadAsync(SessionUploadPayload payload, CancellationToken cancellationToken = default)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        return UploadResult.Ok();
    }
}

public sealed class SessionUploadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"hcp-upload-{Guid.NewGuid():N}");

    private JsonSessionStore CreateStore() =>
        new(Options.Create(new SessionOptions { RootDirectory = _root }));

    private SessionUploadDispatcher CreateDispatcher(
        JsonSessionStore store,
        IUploadGateway gateway,
        SessionUploadOptions? options = null) =>
        new(store, gateway, Options.Create(options ?? new SessionUploadOptions
        {
            MaxAttemptsPerSession = 3,
            RetryDelaySeconds = 0,
            TimeoutSeconds = 5
        }), NullLogger<SessionUploadDispatcher>.Instance);

    private SessionRecord NewRecord() =>
        new(
            Guid.NewGuid(),
            "ST-U",
            null,
            null,
            null,
            DateTimeOffset.UtcNow.AddSeconds(-1),
            DateTimeOffset.UtcNow,
            nameof(WorkflowRunResult.Completed),
            null,
            Array.Empty<SessionStepRecord>());

    [Fact]
    public async Task FileUploadGateway_is_idempotent_by_session_id()
    {
        var destination = Path.Combine(_root, "remote");
        var gateway = new FileUploadGateway(Options.Create(
            new SessionUploadOptions { DestinationDirectory = destination }));
        var id = Guid.NewGuid();

        var first = await gateway.UploadAsync(new SessionUploadPayload(id, "{\"a\":1}"));
        var second = await gateway.UploadAsync(new SessionUploadPayload(id, "{\"a\":2}"));

        Assert.True(first.Success);
        Assert.True(second.Success);
        var file = Path.Combine(destination, $"{id}.json");
        Assert.True(File.Exists(file));
        Assert.Equal("{\"a\":2}", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task Dispatcher_uploads_pending_sessions_and_marks_uploaded()
    {
        var store = CreateStore();
        var recordA = NewRecord();
        var recordB = NewRecord();
        await store.SaveAsync(recordA);
        // Creation-time ordering has coarse NTFS resolution — separate the two pending files.
        await Task.Delay(20);
        await store.SaveAsync(recordB);

        var gateway = new FlakyGateway();
        var dispatcher = CreateDispatcher(store, gateway);
        var events = new List<SessionUploadedEventArgs>();
        dispatcher.SessionUploaded += (_, e) => events.Add(e);

        var uploaded = await dispatcher.UploadPendingAsync();

        Assert.Equal(2, uploaded);
        Assert.Equal(0, dispatcher.PendingCount);
        Assert.Empty(await store.ListPendingAsync());
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_root, "uploaded")).Length);
        Assert.All(events, e => Assert.True(e.Success));
        Assert.Equal(
            new[] { recordA.SessionId, recordB.SessionId },
            gateway.Received.Select(p => p.SessionId));
        // The gateway got the exact persisted JSON.
        Assert.Contains("\"SessionId\"", gateway.Received[0].Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failed_pass_stays_pending_then_retransmits()
    {
        var store = CreateStore();
        var record = NewRecord();
        await store.SaveAsync(record);

        var gateway = new FlakyGateway { FailFirst = 1 };
        var dispatcher = CreateDispatcher(store, gateway, new SessionUploadOptions
        {
            MaxAttemptsPerSession = 1,
            RetryDelaySeconds = 0,
            TimeoutSeconds = 5
        });
        var events = new List<SessionUploadedEventArgs>();
        dispatcher.SessionUploaded += (_, e) => events.Add(e);

        // First pass: gateway down → session stays pending (补传 queue).
        Assert.Equal(0, await dispatcher.UploadPendingAsync());
        Assert.Equal(1, dispatcher.PendingCount);
        Assert.Single(await store.ListPendingAsync());
        var failure = Assert.Single(events);
        Assert.False(failure.Success);
        Assert.Contains("outage", failure.Message, StringComparison.Ordinal);

        // Second pass: gateway recovered → retransmission succeeds.
        Assert.Equal(1, await dispatcher.UploadPendingAsync());
        Assert.Equal(0, dispatcher.PendingCount);
        Assert.Empty(await store.ListPendingAsync());
        Assert.Equal(2, gateway.Calls);   // one failed attempt + one retransmission
    }

    [Fact]
    public async Task Bounded_retry_within_pass_until_success()
    {
        var store = CreateStore();
        await store.SaveAsync(NewRecord());

        var gateway = new FlakyGateway { FailFirst = 1 };
        var dispatcher = CreateDispatcher(store, gateway, new SessionUploadOptions
        {
            MaxAttemptsPerSession = 3,
            RetryDelaySeconds = 0,
            TimeoutSeconds = 5
        });
        var events = new List<SessionUploadedEventArgs>();
        dispatcher.SessionUploaded += (_, e) => events.Add(e);

        Assert.Equal(1, await dispatcher.UploadPendingAsync());

        Assert.Equal(2, gateway.Calls);
        var evt = Assert.Single(events);
        Assert.True(evt.Success);
        Assert.Equal(2, evt.Attempts);
    }

    [Fact]
    public async Task Exhausted_attempts_report_failure_and_stay_pending()
    {
        var store = CreateStore();
        await store.SaveAsync(NewRecord());

        var gateway = new FlakyGateway { FailFirst = 99 };
        var dispatcher = CreateDispatcher(store, gateway, new SessionUploadOptions
        {
            MaxAttemptsPerSession = 2,
            RetryDelaySeconds = 0,
            TimeoutSeconds = 5
        });
        var events = new List<SessionUploadedEventArgs>();
        dispatcher.SessionUploaded += (_, e) => events.Add(e);

        Assert.Equal(0, await dispatcher.UploadPendingAsync());

        Assert.Equal(2, gateway.Calls);   // bounded: attempts capped at MaxAttemptsPerSession
        var evt = Assert.Single(events);
        Assert.False(evt.Success);
        Assert.Equal(2, evt.Attempts);
        Assert.Single(await store.ListPendingAsync());
    }

    [Fact]
    public async Task Gateway_timeout_fails_the_attempt()
    {
        var store = CreateStore();
        await store.SaveAsync(NewRecord());

        var dispatcher = CreateDispatcher(store, new SlowGateway(), new SessionUploadOptions
        {
            MaxAttemptsPerSession = 1,
            RetryDelaySeconds = 0,
            TimeoutSeconds = 1
        });
        var events = new List<SessionUploadedEventArgs>();
        dispatcher.SessionUploaded += (_, e) => events.Add(e);

        Assert.Equal(0, await dispatcher.UploadPendingAsync());

        var evt = Assert.Single(events);
        Assert.False(evt.Success);
        Assert.Contains("timeout", evt.Message, StringComparison.Ordinal);
        Assert.Single(await store.ListPendingAsync());
    }

    [Fact]
    public async Task TryReadPending_returns_json_then_null_after_upload()
    {
        var store = CreateStore();
        var record = NewRecord();
        await store.SaveAsync(record);

        var json = await store.TryReadPendingAsync(record.SessionId);
        Assert.NotNull(json);
        Assert.Contains(record.SessionId.ToString(), json, StringComparison.Ordinal);

        await store.TryMarkUploadedAsync(record.SessionId);
        Assert.Null(await store.TryReadPendingAsync(record.SessionId));
    }

    [Fact]
    public void AddSessionUpload_registers_gateway_and_dispatcher()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Upload:Enabled"] = "false",
                ["Upload:IntervalSeconds"] = "60"
            })
            .Build();

        // Realistic wiring: session persistence + upload together (as Station.App does).
        services.AddLogging();
        services.AddSessionUpload(configuration);
        services.AddStationSession(configuration);

        using var provider = services.BuildServiceProvider();
        Assert.IsType<FileUploadGateway>(provider.GetRequiredService<IUploadGateway>());
        Assert.NotNull(provider.GetRequiredService<SessionUploadDispatcher>());
        Assert.Contains(provider.GetServices<IHostedService>(), s => s is SessionUploadDispatcher);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
