using Device.Contracts.Tags;
using Device.Tags;

namespace Station.Alarms.Tests;

public sealed class AlarmHistoryRecorderTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow;

    private static TagSnapshot Snap(string tagId, TagQuality quality, DateTimeOffset? at = null) =>
        new(tagId, "x", null, quality, at ?? T0);

    [Fact]
    public void Engine_transitions_land_in_history_with_definition_context()
    {
        var store = new JsonlAlarmHistoryStore(new AlarmHistoryOptions { Enabled = false });
        var tagStore = new InMemoryTagStore();
        var engine = new AlarmEngine(tagStore, new[]
        {
            new AlarmDefinition
            {
                AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality,
                Severity = AlarmSeverity.Error, Latching = true
            }
        });
        _ = new AlarmHistoryRecorder(engine, store);

        tagStore.Publish(Snap("t1", TagQuality.Bad));                 // Triggered
        engine.TryAcknowledge("A1");                                  // Acknowledged
        tagStore.Publish(Snap("t1", TagQuality.Good, T0.AddSeconds(1))); // Cleared

        var events = store.Query(new AlarmHistoryQuery { MaxCount = 10 });
        Assert.Equal(
            new[] { AlarmEventKind.Cleared, AlarmEventKind.Acknowledged, AlarmEventKind.Triggered },
            events.Select(e => e.EventKind));
        Assert.All(events, e =>
        {
            Assert.Equal("A1", e.AlarmId);
            Assert.Equal("t1", e.SourceTagId);
            Assert.Equal(AlarmSeverity.Error, e.Severity);
        });
    }

    [Fact]
    public void Shelve_and_unshelve_are_recorded_with_details()
    {
        var store = new JsonlAlarmHistoryStore(new AlarmHistoryOptions { Enabled = false });
        var engine = new AlarmEngine(new InMemoryTagStore(), new[]
        {
            new AlarmDefinition { AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality }
        });
        _ = new AlarmHistoryRecorder(engine, store);

        engine.TryShelve("A1", TimeSpan.FromMinutes(30), "sensor swap");
        engine.TryUnshelve("A1");

        var events = store.Query(new AlarmHistoryQuery { MaxCount = 10 });
        Assert.Equal(
            new[] { AlarmEventKind.Unshelved, AlarmEventKind.Shelved },
            events.Select(e => e.EventKind));
        Assert.Equal("sensor swap", events[1].Detail);
        Assert.Equal("manual unshelve", events[0].Detail);
    }
}
