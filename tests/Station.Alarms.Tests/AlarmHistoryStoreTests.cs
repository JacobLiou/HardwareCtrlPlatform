namespace Station.Alarms.Tests;

public sealed class AlarmHistoryStoreTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "station-alarm-history-tests", Guid.NewGuid().ToString("N"));

    private static AlarmEvent Ev(
        string alarmId = "A1",
        AlarmEventKind kind = AlarmEventKind.Triggered,
        DateTimeOffset? at = null) =>
        new(Guid.NewGuid(), alarmId, "t1", AlarmSeverity.Warning, kind, at ?? DateTimeOffset.UtcNow, "detail");

    [Fact]
    public void Append_persists_jsonl_and_query_returns_newest_first()
    {
        var store = CreateStore();
        var t0 = DateTimeOffset.UtcNow;
        store.Append(Ev("A1", at: t0));
        store.Append(Ev("A2", at: t0.AddSeconds(1)));
        store.Append(Ev("A1", AlarmEventKind.Cleared, t0.AddSeconds(2)));

        var file = Assert.Single(Directory.GetFiles(_directory, "alarm-history-*.jsonl"));
        Assert.Equal(3, CountLinesShared(file));

        var all = store.Query(new AlarmHistoryQuery { MaxCount = 10 });
        Assert.Equal(3, all.Count);
        Assert.Equal(t0.AddSeconds(2), all[0].TimestampUtc);   // newest first
        Assert.Equal(t0, all[2].TimestampUtc);
    }

    [Fact]
    public void Query_filters_by_alarm_id_event_kind_and_time()
    {
        var store = CreateStore();
        var t0 = DateTimeOffset.UtcNow;
        store.Append(Ev("A1", AlarmEventKind.Triggered, t0));
        store.Append(Ev("A2", AlarmEventKind.Triggered, t0.AddSeconds(1)));
        store.Append(Ev("A1", AlarmEventKind.Shelved, t0.AddSeconds(2)));

        var a1 = store.Query(new AlarmHistoryQuery { AlarmId = "a1" });
        Assert.Equal(2, a1.Count);
        Assert.All(a1, e => Assert.Equal("A1", e.AlarmId));   // case-insensitive

        var shelved = store.Query(new AlarmHistoryQuery { EventKind = AlarmEventKind.Shelved });
        Assert.Single(shelved);

        var late = store.Query(new AlarmHistoryQuery { FromUtc = t0.AddSeconds(1).AddMilliseconds(1) });
        Assert.Single(late);
    }

    [Fact]
    public void Restart_replays_recent_history()
    {
        var first = CreateStore();
        var t0 = DateTimeOffset.UtcNow;
        first.Append(Ev("A1", AlarmEventKind.Triggered, t0));
        first.Append(Ev("A1", AlarmEventKind.Acknowledged, t0.AddSeconds(1)));

        var restarted = CreateStore();
        restarted.LoadRecentHistory();
        var replayed = restarted.Query(new AlarmHistoryQuery { MaxCount = 10 });
        Assert.Equal(2, replayed.Count);
        Assert.Equal(AlarmEventKind.Acknowledged, replayed[0].EventKind);
        Assert.Equal("A1", replayed[0].AlarmId);
        Assert.Equal("t1", replayed[0].SourceTagId);   // definition context survives the round-trip
        Assert.Equal("detail", replayed[0].Detail);
    }

    [Fact]
    public void In_memory_window_truncates_at_the_old_end()
    {
        var store = new JsonlAlarmHistoryStore(
            new AlarmHistoryOptions { RootDirectory = _directory, MaxEntries = 3 });
        var t0 = DateTimeOffset.UtcNow;
        for (var i = 0; i < 5; i++)
        {
            store.Append(Ev("A" + i, at: t0.AddSeconds(i)));
        }

        var window = store.Query(new AlarmHistoryQuery { MaxCount = 10 });
        Assert.Equal(3, window.Count);
        Assert.Equal("A4", window[0].AlarmId);   // newest kept
        Assert.Equal("A2", window[2].AlarmId);   // oldest visible = first dropped is A0/A1

        var restarted = CreateStore(options => options.MaxEntries = 3);
        restarted.LoadRecentHistory();
        Assert.Equal(3, restarted.Query(new AlarmHistoryQuery { MaxCount = 10 }).Count);
    }

    [Fact]
    public void Statistics_count_triggers_per_alarm_most_frequent_first()
    {
        var store = CreateStore();
        var t0 = DateTimeOffset.UtcNow;
        store.Append(Ev("A1", AlarmEventKind.Triggered, t0));
        store.Append(Ev("A1", AlarmEventKind.Triggered, t0.AddSeconds(1)));
        store.Append(Ev("A2", AlarmEventKind.Triggered, t0.AddSeconds(2)));
        store.Append(Ev("A1", AlarmEventKind.Acknowledged, t0.AddSeconds(3)));   // not counted
        store.Append(Ev("A2", AlarmEventKind.Triggered, t0.AddSeconds(4)));
        store.Append(Ev("A2", AlarmEventKind.Triggered, t0.AddSeconds(5)));

        var statistics = store.GetStatistics(10);
        Assert.Equal(2, statistics.Count);
        Assert.Equal("A2", statistics[0].AlarmId);   // 3 triggers
        Assert.Equal(3, statistics[0].Count);
        Assert.Equal(t0.AddSeconds(2), statistics[0].FirstTriggeredUtc);
        Assert.Equal(t0.AddSeconds(5), statistics[0].LastTriggeredUtc);
        Assert.Equal(2, statistics[1].Count);
    }

    [Fact]
    public void Disabled_persists_nothing_but_keeps_queries_working()
    {
        var store = new JsonlAlarmHistoryStore(
            new AlarmHistoryOptions { RootDirectory = _directory, Enabled = false });
        store.Append(Ev());

        Assert.False(Directory.Exists(_directory) && Directory.GetFiles(_directory).Length > 0);
        Assert.Single(store.Query(new AlarmHistoryQuery()));
    }

    private JsonlAlarmHistoryStore CreateStore(Action<AlarmHistoryOptions>? configure = null)
    {
        var options = new AlarmHistoryOptions { RootDirectory = _directory };
        configure?.Invoke(options);
        return new JsonlAlarmHistoryStore(options);
    }

    /// <summary>Counts lines while the store still holds the file open for append.</summary>
    private static int CountLinesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var count = 0;
        while (reader.ReadLine() is not null)
        {
            count++;
        }

        return count;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
