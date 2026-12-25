using Microsoft.Extensions.Logging;

namespace Station.Alarms;

/// <summary>
/// Subscribes to <see cref="IAlarmEngine.AlarmChanged"/> and persists every transition
/// (trigger / ack / clear / shelve / unshelve) into <see cref="IAlarmHistoryStore"/>.
/// Same pattern as <see cref="Station.Session.SessionRecorder"/>: engine stays unaware
/// of persistence, the host wires this once.
/// </summary>
public sealed class AlarmHistoryRecorder
{
    private readonly IAlarmHistoryStore _store;
    private readonly ILogger<AlarmHistoryRecorder>? _logger;

    public AlarmHistoryRecorder(
        IAlarmEngine engine,
        IAlarmHistoryStore store,
        ILogger<AlarmHistoryRecorder>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(engine);

        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger;
        engine.AlarmChanged += OnAlarmChanged;
    }

    private void OnAlarmChanged(object? sender, AlarmChangeEventArgs e)
    {
        try
        {
            _store.Append(new AlarmEvent(
                Guid.NewGuid(),
                e.Alarm.AlarmId,
                e.Alarm.Definition.SourceTagId,
                e.Alarm.Definition.Severity,
                ToEventKind(e.Kind),
                DateTimeOffset.UtcNow,
                e.Detail ?? e.Alarm.TriggerText,
                e.Actor));
        }
        catch (Exception ex)
        {
            // History must never break the alarm path.
            _logger?.LogError(ex, "Alarm history append failed for {AlarmId}", e.Alarm.AlarmId);
        }
    }

    private static AlarmEventKind ToEventKind(AlarmChangeKind kind) => kind switch
    {
        AlarmChangeKind.Triggered => AlarmEventKind.Triggered,
        AlarmChangeKind.Acknowledged => AlarmEventKind.Acknowledged,
        AlarmChangeKind.Cleared => AlarmEventKind.Cleared,
        AlarmChangeKind.Shelved => AlarmEventKind.Shelved,
        AlarmChangeKind.Unshelved => AlarmEventKind.Unshelved,
        _ => AlarmEventKind.Triggered
    };
}
