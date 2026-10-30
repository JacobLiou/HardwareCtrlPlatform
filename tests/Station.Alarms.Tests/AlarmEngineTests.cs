using Device.Contracts.Tags;
using Device.Tags;
using Station.Workflow;

namespace Station.Alarms.Tests;

public sealed class AlarmEngineTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow;

    private static TagSnapshot Snap(string tagId, object? value, TagQuality quality = TagQuality.Good, DateTimeOffset? at = null) =>
        new(tagId, value, null, quality, at ?? T0);

    private static AlarmEngine CreateEngine(params AlarmDefinition[] definitions) =>
        new(new InMemoryTagStore(), definitions);

    [Fact]
    public void Threshold_above_triggers_on_value_over_high()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Threshold,
            Comparator = AlarmComparator.Above, High = 50
        });

        engine.Evaluate(Snap("t1", 49.9));
        Assert.Empty(engine.ActiveAlarms);

        engine.Evaluate(Snap("t1", 50.1, at: T0.AddSeconds(1)));
        var alarm = Assert.Single(engine.ActiveAlarms);
        Assert.Equal("A1", alarm.AlarmId);
        Assert.Contains("50.1", alarm.TriggerText, StringComparison.Ordinal);
        Assert.False(alarm.IsAcknowledged);
    }

    [Fact]
    public void Threshold_outside_uses_low_high_band()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Threshold,
            Comparator = AlarmComparator.Outside, Low = -40, High = 0
        });

        engine.Evaluate(Snap("t1", -10.0));
        Assert.Empty(engine.ActiveAlarms);

        engine.Evaluate(Snap("t1", -55.0, at: T0.AddSeconds(1)));
        Assert.Single(engine.ActiveAlarms);
    }

    [Fact]
    public void Threshold_ignores_bad_quality_and_non_numeric_values()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Threshold,
            Comparator = AlarmComparator.Above, High = 50
        });

        engine.Evaluate(Snap("t1", 100.0, TagQuality.Bad));
        engine.Evaluate(Snap("t1", "NaN", TagQuality.Good));
        engine.Evaluate(Snap("t1", "not-a-number"));

        Assert.Empty(engine.ActiveAlarms);
    }

    [Fact]
    public void Quality_rule_triggers_on_any_non_good_quality()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "Q1", SourceTagId = "t1", Kind = AlarmKind.Quality
        });

        engine.Evaluate(Snap("t1", "OK"));
        Assert.Empty(engine.ActiveAlarms);

        engine.Evaluate(Snap("t1", "OK", TagQuality.Bad, T0.AddSeconds(1)));
        Assert.Single(engine.ActiveAlarms);
    }

    [Fact]
    public void Latched_alarm_stays_active_after_condition_clears_until_acknowledged()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality, Latching = true
        });

        engine.Evaluate(Snap("t1", "x", TagQuality.Bad, T0));
        engine.Evaluate(Snap("t1", "x", TagQuality.Good, T0.AddSeconds(1)));

        var alarm = Assert.Single(engine.ActiveAlarms);
        Assert.False(alarm.ConditionActive);   // condition cleared but latched
        Assert.True(alarm.IsAcknowledged == false);

        Assert.True(engine.TryAcknowledge("A1"));
        Assert.Empty(engine.ActiveAlarms);     // ack releases the latched alarm
    }

    [Fact]
    public void Non_latching_alarm_auto_clears_when_condition_clears()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality, Latching = false
        });

        engine.Evaluate(Snap("t1", "x", TagQuality.Bad, T0));
        Assert.Single(engine.ActiveAlarms);

        engine.Evaluate(Snap("t1", "x", TagQuality.Good, T0.AddSeconds(1)));
        Assert.Empty(engine.ActiveAlarms);
    }

    [Fact]
    public void Acknowledge_while_condition_true_keeps_alarm_active()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality, Latching = true
        });

        engine.Evaluate(Snap("t1", "x", TagQuality.Bad, T0));
        Assert.True(engine.TryAcknowledge("A1"));

        var alarm = Assert.Single(engine.ActiveAlarms);
        Assert.True(alarm.IsAcknowledged);
        Assert.True(alarm.ConditionActive);

        // Condition clears later → acknowledged alarm leaves the list.
        engine.Evaluate(Snap("t1", "x", TagQuality.Good, T0.AddSeconds(2)));
        Assert.Empty(engine.ActiveAlarms);
    }

    [Fact]
    public void TryAcknowledge_is_idempotent_and_rejects_unknown_ids()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality
        });

        Assert.False(engine.TryAcknowledge("missing"));

        engine.Evaluate(Snap("t1", "x", TagQuality.Bad));
        Assert.True(engine.TryAcknowledge("A1"));
        Assert.True(engine.TryAcknowledge("A1"));  // idempotent
        Assert.Single(engine.ActiveAlarms);        // condition still true
    }

    [Fact]
    public void AcknowledgeAll_returns_count()
    {
        var engine = CreateEngine(
            new AlarmDefinition { AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality },
            new AlarmDefinition { AlarmId = "A2", SourceTagId = "t2", Kind = AlarmKind.Quality });

        engine.Evaluate(Snap("t1", "x", TagQuality.Bad));
        engine.Evaluate(Snap("t2", "x", TagQuality.Bad));

        Assert.Equal(2, engine.AcknowledgeAll());

        // Conditions are still true: acknowledged alarms remain active.
        Assert.Equal(2, engine.ActiveAlarms.Count);
        Assert.All(engine.ActiveAlarms, a => Assert.True(a.IsAcknowledged));

        // Once the conditions clear, the acknowledged alarms leave the list.
        engine.Evaluate(Snap("t1", "x", TagQuality.Good));
        engine.Evaluate(Snap("t2", "x", TagQuality.Good));
        Assert.Empty(engine.ActiveAlarms);
    }

    [Fact]
    public void Engine_subscribes_to_tag_store_and_sweeps_initial_state()
    {
        var store = new InMemoryTagStore();
        store.Publish(Snap("t1", "x", TagQuality.Bad));

        var engine = new AlarmEngine(store, new[]
        {
            new AlarmDefinition { AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality }
        });

        // Initial sweep caught the already-bad tag.
        Assert.Single(engine.ActiveAlarms);

        // Live publish (e.g. poller) re-evaluates without a manual Evaluate call.
        store.Publish(Snap("t1", "x", TagQuality.Good, T0.AddSeconds(1)));
        Assert.Single(engine.ActiveAlarms);  // latched
    }

    [Fact]
    public void AlarmChanged_events_report_trigger_ack_and_clear()
    {
        var engine = CreateEngine(new AlarmDefinition
        {
            AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality, Latching = true
        });

        var events = new List<AlarmChangeKind>();
        engine.AlarmChanged += (_, e) => events.Add(e.Kind);

        engine.Evaluate(Snap("t1", "x", TagQuality.Bad));
        engine.TryAcknowledge("A1");
        engine.Evaluate(Snap("t1", "x", TagQuality.Good));

        Assert.Equal(new[] { AlarmChangeKind.Triggered, AlarmChangeKind.Acknowledged, AlarmChangeKind.Cleared }, events);
    }
}

public sealed class NoActiveAlarmsInterlockTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Blocking_active_alarm_rejects_start()
    {
        var store = new InMemoryTagStore();
        var engine = new AlarmEngine(store, new[]
        {
            new AlarmDefinition { AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality }
        });
        var interlock = new NoActiveAlarmsInterlock(engine);
        var workflow = new EmptyWorkflow(interlock);

        Assert.True(interlock.IsSatisfied(out var okReason));
        Assert.Null(okReason);

        store.Publish(new TagSnapshot("t1", "x", null, TagQuality.Bad, T0));

        Assert.False(interlock.IsSatisfied(out var reason));
        Assert.Contains("A1", reason, StringComparison.Ordinal);

        await Assert.ThrowsAsync<WorkflowStartRejectedException>(() => workflow.StartAsync());
    }

    [Fact]
    public async Task Non_blocking_warning_does_not_reject_start()
    {
        var store = new InMemoryTagStore();
        var engine = new AlarmEngine(store, new[]
        {
            new AlarmDefinition
            {
                AlarmId = "W1", SourceTagId = "t1", Kind = AlarmKind.Quality,
                Severity = AlarmSeverity.Warning, BlocksStart = false
            }
        });
        var workflow = new EmptyWorkflow(new NoActiveAlarmsInterlock(engine));

        store.Publish(new TagSnapshot("t1", "x", null, TagQuality.Bad, T0));
        Assert.Single(engine.ActiveAlarms);

        await workflow.StartAsync();
        Assert.Equal(WorkstationState.Idle, workflow.State);
    }

    [Fact]
    public async Task Acknowledged_and_cleared_alarm_allows_start_again()
    {
        var store = new InMemoryTagStore();
        var engine = new AlarmEngine(store, new[]
        {
            new AlarmDefinition { AlarmId = "A1", SourceTagId = "t1", Kind = AlarmKind.Quality, Latching = true }
        });
        var workflow = new EmptyWorkflow(new NoActiveAlarmsInterlock(engine));

        store.Publish(new TagSnapshot("t1", "x", null, TagQuality.Bad, T0));
        await Assert.ThrowsAsync<WorkflowStartRejectedException>(() => workflow.StartAsync());

        store.Publish(new TagSnapshot("t1", "x", null, TagQuality.Good, T0.AddSeconds(1)));
        Assert.True(engine.TryAcknowledge("A1"));

        await workflow.StartAsync();
        Assert.Equal(WorkstationState.Idle, workflow.State);
    }

    private sealed class EmptyWorkflow(IWorkflowInterlock interlock)
        : StationWorkflowBase(interlocks: new[] { interlock })
    {
        protected override Task ExecuteAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}

public sealed class AlarmPlatformOptionsTests
{
    [Fact]
    public void Duplicate_alarm_ids_fail_fast()
    {
        var options = new AlarmPlatformOptions
        {
            Entries =
            {
                new AlarmRuleOptions { AlarmId = "A1", SourceTagId = "t1" },
                new AlarmRuleOptions { AlarmId = "a1", SourceTagId = "t2" }
            }
        };

        Assert.Throws<InvalidOperationException>(() => options.ToDefinitions());
    }

    [Fact]
    public void Threshold_without_required_bound_fails_fast()
    {
        var options = new AlarmPlatformOptions
        {
            Entries =
            {
                new AlarmRuleOptions { AlarmId = "A1", SourceTagId = "t1", Kind = "Threshold", Comparator = "Outside" }
            }
        };

        Assert.Throws<InvalidOperationException>(() => options.ToDefinitions());
    }

    [Fact]
    public void Invalid_kind_fails_fast()
    {
        var options = new AlarmPlatformOptions
        {
            Entries = { new AlarmRuleOptions { AlarmId = "A1", SourceTagId = "t1", Kind = "Magic" } }
        };

        Assert.Throws<InvalidOperationException>(() => options.ToDefinitions());
    }

    [Fact]
    public void Valid_entries_map_to_definitions()
    {
        var options = new AlarmPlatformOptions
        {
            Entries =
            {
                new AlarmRuleOptions
                {
                    AlarmId = "A1", SourceTagId = "t1", Kind = "Threshold", Comparator = "Outside",
                    Low = -40, High = 0, Severity = "Error", Message = "out of range"
                }
            }
        };

        var definition = Assert.Single(options.ToDefinitions());
        Assert.Equal(AlarmKind.Threshold, definition.Kind);
        Assert.Equal(AlarmComparator.Outside, definition.Comparator);
        Assert.Equal(AlarmSeverity.Error, definition.Severity);
        Assert.Equal(-40, definition.Low);
        Assert.Equal(0, definition.High);
        Assert.True(definition.Latching);
        Assert.True(definition.BlocksStart);
    }
}
