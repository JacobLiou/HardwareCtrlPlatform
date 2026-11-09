using Device.Contracts.Tags;
using Device.Tags;
using Station.Workflow;

namespace Station.Alarms.Tests;

public sealed class AlarmShelvingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 9, 8, 0, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNowValue { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => UtcNowValue;
    }

    private static TagSnapshot Snap(string tagId, TagQuality quality, DateTimeOffset? at = null) =>
        new(tagId, "x", null, quality, at ?? T0);

    private static AlarmDefinition Rule(string alarmId = "A1", string tagId = "t1") => new()
    {
        AlarmId = alarmId,
        SourceTagId = tagId,
        Kind = AlarmKind.Quality,
        Latching = false
    };

    [Fact]
    public void Shelved_rule_does_not_evaluate_or_record()
    {
        var time = new FixedTimeProvider(T0);
        var engine = new AlarmEngine(new InMemoryTagStore(), [Rule()], timeProvider: time);

        Assert.True(engine.TryShelve("A1", TimeSpan.FromMinutes(30), "sensor swap"));
        Assert.True(engine.IsShelved("A1"));

        engine.Evaluate(Snap("t1", TagQuality.Bad, T0.AddSeconds(1)));
        Assert.Empty(engine.ActiveAlarms);

        var changes = new List<AlarmChangeKind>();
        engine.AlarmChanged += (_, e) => changes.Add(e.Kind);
        engine.Evaluate(Snap("t1", TagQuality.Bad, T0.AddSeconds(2)));
        Assert.Empty(changes);   // fully suppressed: no trigger events while shelved
    }

    [Fact]
    public void Shelving_an_active_alarm_removes_it_from_the_active_list()
    {
        var time = new FixedTimeProvider(T0);
        var store = new InMemoryTagStore();
        var engine = new AlarmEngine(store, [Rule()], timeProvider: time);
        store.Publish(Snap("t1", TagQuality.Bad));
        Assert.Single(engine.ActiveAlarms);

        var changes = new List<AlarmChangeEventArgs>();
        engine.AlarmChanged += (_, e) => changes.Add(e);

        Assert.True(engine.TryShelve("A1", TimeSpan.FromMinutes(5)));
        Assert.Empty(engine.ActiveAlarms);

        var shelved = Assert.Single(changes, e => e.Kind == AlarmChangeKind.Shelved);
        Assert.Equal("A1", shelved.Alarm.AlarmId);
        Assert.Single(engine.ShelvedAlarms);
    }

    [Fact]
    public void Shelved_alarm_no_longer_blocks_start()
    {
        var time = new FixedTimeProvider(T0);
        var store = new InMemoryTagStore();
        var engine = new AlarmEngine(store, [Rule()], timeProvider: time);
        store.Publish(Snap("t1", TagQuality.Bad));

        var interlock = new NoActiveAlarmsInterlock(engine);
        Assert.False(interlock.IsSatisfied(out _));

        engine.TryShelve("A1", TimeSpan.FromMinutes(5));
        Assert.True(interlock.IsSatisfied(out _));
    }

    [Fact]
    public void Unshelve_retriggers_when_condition_is_still_true()
    {
        var time = new FixedTimeProvider(T0);
        var store = new InMemoryTagStore();
        var engine = new AlarmEngine(store, [Rule()], timeProvider: time);
        store.Publish(Snap("t1", TagQuality.Bad));
        engine.TryShelve("A1", TimeSpan.FromMinutes(5));
        Assert.Empty(engine.ActiveAlarms);

        var changes = new List<AlarmChangeKind>();
        engine.AlarmChanged += (_, e) => changes.Add(e.Kind);

        Assert.True(engine.TryUnshelve("A1"));
        Assert.Contains(AlarmChangeKind.Unshelved, changes);
        Assert.Contains(AlarmChangeKind.Triggered, changes);   // re-evaluated against current value
        Assert.Single(engine.ActiveAlarms);
        Assert.False(engine.IsShelved("A1"));
    }

    [Fact]
    public void Shelve_expires_lazily_and_the_rule_evaluates_again()
    {
        var time = new FixedTimeProvider(T0);
        var engine = new AlarmEngine(new InMemoryTagStore(), [Rule()], timeProvider: time);
        engine.TryShelve("A1", TimeSpan.FromMinutes(30));
        Assert.True(engine.IsShelved("A1"));

        time.UtcNowValue = T0.AddMinutes(31);
        Assert.False(engine.IsShelved("A1"));   // pure check on the getter

        var changes = new List<AlarmChangeEventArgs>();
        engine.AlarmChanged += (_, e) => changes.Add(e);

        engine.Evaluate(Snap("t1", TagQuality.Bad, T0.AddMinutes(31).AddSeconds(1)));
        Assert.Contains(AlarmChangeKind.Unshelved, changes.Select(c => c.Kind));
        Assert.Single(engine.ActiveAlarms);
        Assert.Empty(engine.ShelvedAlarms);
    }

    [Fact]
    public void Shelve_of_never_triggered_rule_is_recorded_but_adds_no_active_alarm()
    {
        var time = new FixedTimeProvider(T0);
        var engine = new AlarmEngine(new InMemoryTagStore(), [Rule()], timeProvider: time);

        var changes = new List<AlarmChangeEventArgs>();
        engine.AlarmChanged += (_, e) => changes.Add(e);

        Assert.True(engine.TryShelve("A1", TimeSpan.FromMinutes(1)));
        var shelved = Assert.Single(changes);
        Assert.Equal(AlarmChangeKind.Shelved, shelved.Kind);
        Assert.Empty(engine.ActiveAlarms);
    }

    [Fact]
    public void Unknown_ids_and_bad_durations_are_rejected()
    {
        var engine = new AlarmEngine(new InMemoryTagStore(), [Rule()]);

        Assert.False(engine.TryShelve("missing", TimeSpan.FromMinutes(1)));
        Assert.False(engine.TryShelve("A1", TimeSpan.Zero));
        Assert.False(engine.TryUnshelve("A1"));
        Assert.False(engine.IsShelved("A1"));
    }

    [Fact]
    public void Reshelving_refreshes_the_expiry()
    {
        var time = new FixedTimeProvider(T0);
        var engine = new AlarmEngine(new InMemoryTagStore(), [Rule()], timeProvider: time);

        engine.TryShelve("A1", TimeSpan.FromMinutes(1));
        time.UtcNowValue = T0.AddSeconds(30);
        engine.TryShelve("A1", TimeSpan.FromMinutes(30));

        time.UtcNowValue = T0.AddMinutes(2);
        Assert.True(engine.IsShelved("A1"));   // second shelve pushed expiry out
        Assert.Single(engine.ShelvedAlarms);  // not duplicated
    }
}
