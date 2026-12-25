namespace Station.Alarms;

/// <summary>One alarm currently in the active list (latched and/or condition still true).</summary>
public sealed class ActiveAlarm
{
    public required AlarmDefinition Definition { get; init; }

    public DateTimeOffset TriggeredAtUtc { get; init; }

    /// <summary>Value / quality that tripped the rule (captured at trigger time).</summary>
    public string? TriggerText { get; init; }

    public bool IsAcknowledged { get; internal set; }

    public DateTimeOffset? AcknowledgedAtUtc { get; internal set; }

    /// <summary>Latest condition evaluation; a latched alarm can be active with a cleared condition.</summary>
    public bool ConditionActive { get; internal set; }

    public string AlarmId => Definition.AlarmId;

    public bool BlocksStart => Definition.BlocksStart;
}

public enum AlarmChangeKind
{
    /// <summary>Condition became true and the alarm entered the active list.</summary>
    Triggered = 0,

    /// <summary>Operator acknowledged a still-active alarm.</summary>
    Acknowledged = 1,

    /// <summary>Alarm left the active list (condition cleared and acknowledged / non-latching).</summary>
    Cleared = 2,

    /// <summary>Alarm was shelved (suppressed) for a duration; it left the active list.</summary>
    Shelved = 3,

    /// <summary>Shelve expired or was removed; the rule evaluates again from the next snapshot.</summary>
    Unshelved = 4
}

public sealed class AlarmChangeEventArgs : EventArgs
{
    public required AlarmChangeKind Kind { get; init; }

    public required ActiveAlarm Alarm { get; init; }

    /// <summary>Optional context (shelve reason, expiry note) for shelving changes.</summary>
    public string? Detail { get; init; }

    public string? Actor { get; init; }
}
