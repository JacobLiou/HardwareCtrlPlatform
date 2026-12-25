using Device.Contracts.Tags;
using Microsoft.Extensions.Logging;
using Station.Security;

namespace Station.Alarms;

/// <summary>
/// Alarm engine: evaluates tag snapshots against <see cref="AlarmDefinition"/> rules,
/// latches triggered alarms until acknowledged, exposes the active list, and supports
/// time-boxed shelving (suppression) of rules.
/// </summary>
public interface IAlarmEngine
{
    /// <summary>Active alarms (oldest first). Cleared alarms leave this list.</summary>
    IReadOnlyList<ActiveAlarm> ActiveAlarms { get; }

    /// <summary>Currently shelved (suppressed) rules, oldest shelve first.</summary>
    IReadOnlyList<ShelvedAlarm> ShelvedAlarms { get; }

    /// <summary>Raised on trigger / acknowledge / clear / shelve / unshelve. May fire on the tag poller thread.</summary>
    event EventHandler<AlarmChangeEventArgs>? AlarmChanged;

    /// <summary>Evaluate one snapshot against the rules bound to its tag.</summary>
    void Evaluate(TagSnapshot snapshot);

    /// <summary>Acknowledge one active alarm. Returns false for unknown / inactive ids.</summary>
    bool TryAcknowledge(string alarmId);

    /// <summary>Acknowledge every active alarm. Returns the number acknowledged.</summary>
    int AcknowledgeAll();

    /// <summary>
    /// Shelves a rule for <paramref name="duration"/>: an active instance leaves the list and the
    /// rule is not evaluated (not even recorded) until unshelved. Returns false for unknown ids.
    /// </summary>
    bool TryShelve(string alarmId, TimeSpan duration, string? reason = null);

    /// <summary>Removes a shelve early and re-evaluates the rule against the current tag values.</summary>
    bool TryUnshelve(string alarmId);

    /// <summary>True while the rule is shelved and the shelve has not expired.</summary>
    bool IsShelved(string alarmId);
}

/// <summary>One rule currently shelved (suppressed). Expiry is enforced lazily.</summary>
public sealed record ShelvedAlarm(
    AlarmDefinition Definition,
    DateTimeOffset ShelvedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string? Reason,
    ActiveAlarm? SuppressedAlarm = null)
{
    public string AlarmId => Definition.AlarmId;
}

/// <summary>
/// Standard SCADA semantics:
/// <![CDATA[condition true → Triggered (unack)]]>;
/// acknowledged while condition true → stays active (acknowledged);
/// cleared when condition is false AND (acknowledged OR rule is non-latching);
/// shelved → out of the active list and out of evaluation until unshelve / expiry.
/// </summary>
public sealed class AlarmEngine : IAlarmEngine
{
    private readonly object _gate = new();
    private readonly ILogger? _logger;
    private readonly ITagStore _tagStore;
    private readonly TimeProvider _timeProvider;
    private readonly IOperationAuthorizer? _authorization;
    private string? Actor => _authorization?.CurrentOperator.Subject;
    private readonly Dictionary<string, List<AlarmDefinition>> _rulesByTag =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AlarmDefinition> _rulesById =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActiveAlarm> _active =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ShelvedAlarm> _shelved =
        new(StringComparer.OrdinalIgnoreCase);

    public AlarmEngine(
        ITagStore tagStore,
        IEnumerable<AlarmDefinition> definitions,
        ILogger<AlarmEngine>? logger = null,
        TimeProvider? timeProvider = null,
        bool evaluateExisting = true,
        IOperationAuthorizer? authorization = null)
    {
        ArgumentNullException.ThrowIfNull(tagStore);

        _tagStore = tagStore;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _authorization = authorization;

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
        if (evaluateExisting)
        {
            EvaluateExisting();
        }
    }

    /// <summary>
    /// Evaluates the current tag snapshot. Hosts that must subscribe to
    /// <see cref="AlarmChanged"/> before the startup sweep call this after wiring recorders.
    /// </summary>
    public void EvaluateExisting()
    {
        foreach (var snapshot in _tagStore.Snapshot())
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

    public IReadOnlyList<ShelvedAlarm> ShelvedAlarms
    {
        get
        {
            lock (_gate)
            {
                var now = _timeProvider.GetUtcNow();
                return _shelved.Values
                    .Where(s => s.ExpiresAtUtc > now)
                    .OrderBy(s => s.ShelvedAtUtc)
                    .ToArray();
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
            var now = _timeProvider.GetUtcNow();
            foreach (var rule in rules)
            {
                if (ExpireShelve_NoLock(rule, now) is { } expired)
                {
                    (pending ??= []).Add(expired);
                    // Fall through: the expired rule evaluates against this snapshot right away.
                }
                else if (_shelved.ContainsKey(rule.AlarmId))
                {
                    // Shelved (not expired): suppressed entirely — no trigger, no record.
                    continue;
                }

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
                        TriggeredAtUtc = now,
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
        _authorization?.Require(SecurityOperation.AcknowledgeAlarm, alarmId);

        AlarmChangeEventArgs? change = null;
        lock (_gate)
        {
            if (!_active.TryGetValue(alarmId, out var alarm) || alarm.IsAcknowledged)
            {
                return alarm?.IsAcknowledged == true;
            }

            alarm.IsAcknowledged = true;
            alarm.AcknowledgedAtUtc = _timeProvider.GetUtcNow();
            change = alarm.ConditionActive
                ? new AlarmChangeEventArgs { Kind = AlarmChangeKind.Acknowledged, Alarm = alarm, Actor = Actor }
                : new AlarmChangeEventArgs { Kind = AlarmChangeKind.Cleared, Alarm = alarm, Actor = Actor };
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

    public bool TryShelve(string alarmId, TimeSpan duration, string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alarmId);
        if (duration <= TimeSpan.Zero)
        {
            return false;
        }

        _authorization?.Require(SecurityOperation.ShelveAlarm, alarmId);
        AlarmChangeEventArgs change;
        lock (_gate)
        {
            if (!_rulesById.TryGetValue(alarmId, out var rule))
            {
                return false;
            }

            var now = _timeProvider.GetUtcNow();
            var suppressed = _active.TryGetValue(alarmId, out var active) ? active : null;
            _shelved[alarmId] = new ShelvedAlarm(rule, now, now.Add(duration), reason, suppressed);
            if (suppressed is not null)
            {
                _active.Remove(alarmId);
            }

            change = new AlarmChangeEventArgs
            {
                Kind = AlarmChangeKind.Shelved,
                Alarm = suppressed ?? Synthesize(rule, now),
                Detail = reason,
                Actor = Actor
            };
        }

        LogChange(change);
        AlarmChanged?.Invoke(this, change);
        return true;
    }

    public bool TryUnshelve(string alarmId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alarmId);
        _authorization?.Require(SecurityOperation.ShelveAlarm, alarmId);

        ShelvedAlarm shelved;
        lock (_gate)
        {
            if (!_shelved.Remove(alarmId, out var removed))
            {
                return false;
            }

            shelved = removed;
        }

        var change = new AlarmChangeEventArgs
        {
            Kind = AlarmChangeKind.Unshelved,
            Alarm = shelved.SuppressedAlarm ?? Synthesize(shelved.Definition, shelved.ShelvedAtUtc),
            Detail = "manual unshelve",
            Actor = Actor
        };
        LogChange(change);
        AlarmChanged?.Invoke(this, change);

        // Re-evaluate the rule against the current tag values: a still-true condition
        // must re-enter the active list immediately, not wait for the next poll.
        foreach (var snapshot in _tagStore.Snapshot().Where(s =>
                     string.Equals(s.TagId, shelved.Definition.SourceTagId, StringComparison.OrdinalIgnoreCase)))
        {
            Evaluate(snapshot);
        }

        return true;
    }

    public bool IsShelved(string alarmId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alarmId);

        lock (_gate)
        {
            return _shelved.TryGetValue(alarmId, out var shelved)
                && shelved.ExpiresAtUtc > _timeProvider.GetUtcNow();
        }
    }

    /// <summary>
    /// Removes an expired shelve under the lock. Returns the Unshelved change when the shelve
    /// expired in this call; null while still shelved or never shelved.
    /// </summary>
    private AlarmChangeEventArgs? ExpireShelve_NoLock(AlarmDefinition rule, DateTimeOffset now)
    {
        if (!_shelved.TryGetValue(rule.AlarmId, out var shelved))
        {
            return null;
        }

        if (shelved.ExpiresAtUtc > now)
        {
            return null;
        }

        _shelved.Remove(rule.AlarmId);
        return new AlarmChangeEventArgs
        {
            Kind = AlarmChangeKind.Unshelved,
            Alarm = shelved.SuppressedAlarm ?? Synthesize(rule, shelved.ShelvedAtUtc),
            Detail = "shelve expired"
        };
    }

    private static ActiveAlarm Synthesize(AlarmDefinition rule, DateTimeOffset atUtc) => new()
    {
        Definition = rule,
        TriggeredAtUtc = atUtc,
        ConditionActive = false
    };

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
            case AlarmChangeKind.Shelved:
                _logger.LogWarning("Alarm shelved: {AlarmId} ({Detail})", change.Alarm.AlarmId, change.Detail ?? "no reason");
                break;
            case AlarmChangeKind.Unshelved:
                _logger.LogInformation("Alarm unshelved: {AlarmId} ({Detail})", change.Alarm.AlarmId, change.Detail ?? "");
                break;
        }
    }
}
