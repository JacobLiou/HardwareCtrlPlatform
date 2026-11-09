using Device.Contracts.Tags;
using Microsoft.Extensions.Logging;

namespace Station.Alarms;

/// <summary>
/// Alarm engine: evaluates tag snapshots against <see cref="AlarmDefinition"/> rules,
/// latches triggered alarms until acknowledged, and exposes the active list.
/// </summary>
public interface IAlarmEngine
{
    /// <summary>Active alarms (oldest first). Cleared alarms leave this list.</summary>
    IReadOnlyList<ActiveAlarm> ActiveAlarms { get; }

    /// <summary>Raised on trigger / acknowledge / clear. May fire on the tag poller thread.</summary>
    event EventHandler<AlarmChangeEventArgs>? AlarmChanged;

    /// <summary>Evaluate one snapshot against the rules bound to its tag.</summary>
    void Evaluate(TagSnapshot snapshot);

    /// <summary>Acknowledge one active alarm. Returns false for unknown / inactive ids.</summary>
    bool TryAcknowledge(string alarmId);

    /// <summary>Acknowledge every active alarm. Returns the number acknowledged.</summary>
    int AcknowledgeAll();
}

/// <summary>
/// Standard SCADA semantics:
/// <![CDATA[condition true → Triggered (unack)]]>;
/// acknowledged while condition true → stays active (acknowledged);
/// cleared when condition is false AND (acknowledged OR rule is non-latching).
/// </summary>
public sealed class AlarmEngine : IAlarmEngine
{
    private readonly object _gate = new();
    private readonly ILogger? _logger;
    private readonly Dictionary<string, List<AlarmDefinition>> _rulesByTag =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AlarmDefinition> _rulesById =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActiveAlarm> _active =
        new(StringComparer.OrdinalIgnoreCase);

    public AlarmEngine(
        ITagStore tagStore,
        IEnumerable<AlarmDefinition> definitions,
        ILogger<AlarmEngine>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(tagStore);

        foreach (var definition in definitions)
        {
            _rulesById[definition.AlarmId] = definition;
            if (!_rulesByTag.TryGetValue(definition.SourceTagId, out var list))
            {
                _rulesByTag[definition.SourceTagId] = list = [];
            }

            list.Add(definition);
        }

        _logger = logger;

        tagStore.Changed += OnTagChanged;
        foreach (var snapshot in tagStore.Snapshot())
        {
            Evaluate(snapshot);
        }
    }

    public IReadOnlyList<ActiveAlarm> ActiveAlarms
    {
        get
        {
            lock (_gate)
            {
                return _active.Values.OrderBy(a => a.TriggeredAtUtc).ToArray();
            }
        }
    }

    public event EventHandler<AlarmChangeEventArgs>? AlarmChanged;

    public void Evaluate(TagSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (!_rulesByTag.TryGetValue(snapshot.TagId, out var rules))
        {
            return;
        }

        List<AlarmChangeEventArgs>? pending = null;
        lock (_gate)
        {
            foreach (var rule in rules)
            {
                var matches = rule.Matches(snapshot, out var triggerText);
                if (_active.TryGetValue(rule.AlarmId, out var alarm))
                {
                    alarm.ConditionActive = matches;
                    if (!matches && (!rule.Latching || alarm.IsAcknowledged))
                    {
                        _active.Remove(rule.AlarmId);
                        (pending ??= []).Add(new AlarmChangeEventArgs { Kind = AlarmChangeKind.Cleared, Alarm = alarm });
                    }
                }
                else if (matches)
                {
                    alarm = new ActiveAlarm
                    {
                        Definition = rule,
                        TriggeredAtUtc = DateTimeOffset.UtcNow,
                        TriggerText = triggerText,
                        ConditionActive = true
                    };
                    _active[rule.AlarmId] = alarm;
                    (pending ??= []).Add(new AlarmChangeEventArgs { Kind = AlarmChangeKind.Triggered, Alarm = alarm });
                }
            }
        }

        if (pending is not null)
        {
            RaiseChanges(pending);
        }
    }

    public bool TryAcknowledge(string alarmId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alarmId);

        AlarmChangeEventArgs? change = null;
        lock (_gate)
        {
            if (!_active.TryGetValue(alarmId, out var alarm) || alarm.IsAcknowledged)
            {
                return alarm?.IsAcknowledged == true;
            }

            alarm.IsAcknowledged = true;
            alarm.AcknowledgedAtUtc = DateTimeOffset.UtcNow;
            change = alarm.ConditionActive
                ? new AlarmChangeEventArgs { Kind = AlarmChangeKind.Acknowledged, Alarm = alarm }
                : new AlarmChangeEventArgs { Kind = AlarmChangeKind.Cleared, Alarm = alarm };
            if (!alarm.ConditionActive)
            {
                // Latched alarm with a cleared condition: acknowledging releases it.
                _active.Remove(alarmId);
            }
        }

        if (change is not null)
        {
            LogChange(change);
            AlarmChanged?.Invoke(this, change);
        }

        return true;
    }

    public int AcknowledgeAll()
    {
        string[] ids;
        lock (_gate)
        {
            ids = _active.Values.Where(a => !a.IsAcknowledged).Select(a => a.AlarmId).ToArray();
        }

        var count = 0;
        foreach (var id in ids)
        {
            if (TryAcknowledge(id))
            {
                count++;
            }
        }

        return count;
    }

    private void OnTagChanged(TagSnapshot snapshot) => Evaluate(snapshot);

    private void RaiseChanges(List<AlarmChangeEventArgs> changes)
    {
        foreach (var change in changes)
        {
            LogChange(change);
            AlarmChanged?.Invoke(this, change);
        }
    }

    private void LogChange(AlarmChangeEventArgs change)
    {
        if (_logger is null)
        {
            return;
        }

        switch (change.Kind)
        {
            case AlarmChangeKind.Triggered:
                if (change.Alarm.Definition.Severity == AlarmSeverity.Error)
                {
                    _logger.LogError("Alarm triggered: {AlarmId} ({Trigger})", change.Alarm.AlarmId, change.Alarm.TriggerText);
                }
                else
                {
                    _logger.LogWarning("Alarm triggered: {AlarmId} ({Trigger})", change.Alarm.AlarmId, change.Alarm.TriggerText);
                }

                break;
            case AlarmChangeKind.Acknowledged:
                _logger.LogInformation("Alarm acknowledged: {AlarmId}", change.Alarm.AlarmId);
                break;
            case AlarmChangeKind.Cleared:
                _logger.LogInformation("Alarm cleared: {AlarmId}", change.Alarm.AlarmId);
                break;
        }
    }
}
