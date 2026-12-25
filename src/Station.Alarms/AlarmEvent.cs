using System.Text.Json.Serialization;

namespace Station.Alarms;

public enum AlarmEventKind
{
    Triggered = 0,
    Acknowledged = 1,
    Cleared = 2,
    Shelved = 3,
    Unshelved = 4
}

/// <summary>
/// One persisted alarm transition (trigger / ack / clear / shelve / unshelve).
/// Immutable and self-contained so it survives restarts and serialization.
/// </summary>
public sealed record AlarmEvent(
    Guid EventId,
    string AlarmId,
    string SourceTagId,
    AlarmSeverity Severity,
    AlarmEventKind EventKind,
    DateTimeOffset TimestampUtc,
    string? Detail,
    string? Actor = null)
{
    [JsonIgnore]
    public string KindText => EventKind.ToString();

    [JsonIgnore]
    public string SeverityText => Severity.ToString();
}

/// <summary>Query filter for <c>IAlarmHistoryStore.Query</c>; results are newest-first.</summary>
public sealed record AlarmHistoryQuery
{
    public DateTimeOffset? FromUtc { get; init; }

    public DateTimeOffset? ToUtc { get; init; }

    public string? AlarmId { get; init; }

    public AlarmEventKind? EventKind { get; init; }

    /// <summary>Max rows to return (default 200, newest first).</summary>
    public int MaxCount { get; init; } = 200;
}

/// <summary>Trigger-count aggregate per alarm id (maintenance priority signal).</summary>
public sealed record AlarmCountSummary(
    string AlarmId,
    int Count,
    DateTimeOffset FirstTriggeredUtc,
    DateTimeOffset LastTriggeredUtc);

/// <summary>
/// Options for the JSONL alarm history store, bound from <c>Alarms:History</c>.
/// </summary>
public sealed class AlarmHistoryOptions
{
    /// <summary>Master switch. When false nothing is persisted and queries return empty.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Root directory; default <c>{AppContext.BaseDirectory}/alarms</c>.</summary>
    public string? RootDirectory { get; set; }

    /// <summary>In-memory window size (newest kept). Files always keep every event.</summary>
    public int MaxEntries { get; set; } = 1000;

    /// <summary>Delete history files older than N days on day rollover; ≤0 disables cleanup.</summary>
    public int RetentionDays { get; set; } = 30;
}

public interface IAlarmHistoryStore
{
    /// <summary>Persists one event (memory window + JSONL file). Never throws.</summary>
    void Append(AlarmEvent alarmEvent);

    /// <summary>Matching events, newest first.</summary>
    IReadOnlyList<AlarmEvent> Query(AlarmHistoryQuery query);

    /// <summary>Trigger counts per alarm id, most frequent first.</summary>
    IReadOnlyList<AlarmCountSummary> GetStatistics(int maxAlarms = 10);
}
