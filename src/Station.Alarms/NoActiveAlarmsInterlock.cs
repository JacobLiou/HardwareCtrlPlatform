using Station.Workflow;

namespace Station.Alarms;

/// <summary>
/// Start gate: rejects Start while any active alarm with <c>BlocksStart</c> is in the engine
/// (latched-unacknowledged or condition still true). Register via <see cref="AlarmServiceCollectionExtensions.AddAlarmPlatform"/>.
/// </summary>
public sealed class NoActiveAlarmsInterlock(IAlarmEngine engine) : IWorkflowInterlock
{
    public string Name => "NoActiveAlarms";

    public bool IsSatisfied(out string? reason)
    {
        var blocking = engine.ActiveAlarms.Where(a => a.BlocksStart).ToArray();
        if (blocking.Length == 0)
        {
            reason = null;
            return true;
        }

        reason = $"{blocking.Length} active blocking alarm(s): {string.Join(", ", blocking.Select(a => a.AlarmId))}";
        return false;
    }
}
