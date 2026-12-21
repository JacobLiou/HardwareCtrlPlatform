using System.IO;
using Microsoft.Extensions.Options;
using Station.Session;
using Station.Workflow;

namespace Station.App.Tests;

public sealed class SessionHistoryViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"hcp-vm-history-{Guid.NewGuid():N}");

    private JsonSessionStore CreateStore() =>
        new(Options.Create(new SessionOptions { RootDirectory = _root }));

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
    public async Task Load_populates_rows_newest_first_and_summary_text()
    {
        var store = CreateStore();
        var oldest = NewRecord(DateTimeOffset.UtcNow.AddMinutes(-10));
        var newest = NewRecord(DateTimeOffset.UtcNow, nameof(WorkflowRunResult.Faulted));
        await store.SaveAsync(oldest);
        await store.SaveAsync(newest);
        await store.TryMarkUploadedAsync(oldest.SessionId);

        var viewModel = new Station.App.ViewModels.SessionHistoryViewModel(store);
        await viewModel.LastLoad!;

        Assert.Equal(2, viewModel.Sessions.Count);
        Assert.Equal(newest.SessionId, viewModel.Sessions[0].SessionId);
        Assert.Equal("Faulted", viewModel.Sessions[0].ResultText);
        Assert.Equal("boom", viewModel.Sessions[0].FaultText);
        Assert.Equal("Uploaded", viewModel.Sessions[1].StateText);
        Assert.Equal("Pending", viewModel.Sessions[0].StateText);
        Assert.Contains("1 pending", viewModel.SummaryText);
        Assert.Contains("1 pass", viewModel.SummaryText);
        Assert.Contains("1 fail", viewModel.SummaryText);
    }

    [Fact]
    public async Task Selecting_a_session_loads_step_and_measurement_detail()
    {
        var store = CreateStore();
        var record = NewRecord(
            DateTimeOffset.UtcNow,
            measurements: new Dictionary<string, object?> { ["PM-01.Power"] = -3.25 });
        await store.SaveAsync(record);

        var viewModel = new Station.App.ViewModels.SessionHistoryViewModel(store);
        await viewModel.LastLoad!;

        viewModel.SelectedSession = viewModel.Sessions[0];
        await viewModel.LastDetailLoad!;

        var item = viewModel.Sessions[0];
        Assert.Equal(2, item.Steps.Count);
        Assert.Equal("measure", item.Steps[1].Name);
        Assert.Equal("sensor timeout on retry", item.Steps[1].ErrorText);
        var measurement = Assert.Single(item.Measurements);
        Assert.Equal("PM-01.Power", measurement.Key);
        Assert.Equal("-3.25", measurement.ValueText);
        Assert.Contains("2 steps", item.DetailText);
        Assert.Contains("1 measurements", item.DetailText);
    }

    [Fact]
    public async Task Refresh_command_reloads_newly_saved_sessions()
    {
        var store = CreateStore();
        await store.SaveAsync(NewRecord(DateTimeOffset.UtcNow.AddMinutes(-5)));

        var viewModel = new Station.App.ViewModels.SessionHistoryViewModel(store);
        await viewModel.LastLoad!;
        Assert.Single(viewModel.Sessions);

        await store.SaveAsync(NewRecord(DateTimeOffset.UtcNow));
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Sessions.Count);
    }

    [Fact]
    public async Task Load_with_empty_store_shows_placeholder()
    {
        var viewModel = new Station.App.ViewModels.SessionHistoryViewModel(CreateStore());
        await viewModel.LastLoad!;

        Assert.Empty(viewModel.Sessions);
        Assert.Equal("No sessions yet", viewModel.SummaryText);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
