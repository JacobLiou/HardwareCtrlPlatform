using Station.Alarms;

namespace Station.App.ViewModels;

/// <summary>UI projection of one alarm history row (store stays MVVM-free).</summary>
public sealed class AlarmHistoryItemViewModel
{
    public AlarmHistoryItemViewModel(AlarmEvent alarmEvent)
    {
        TimeText = alarmEvent.TimestampUtc.ToLocalTime().ToString("MM-dd HH:mm:ss");
        EventText = alarmEvent.EventKind.ToString();
        AlarmIdText = alarmEvent.AlarmId;
        SeverityText = alarmEvent.Severity.ToString();
        DetailText = alarmEvent.Detail ?? "";
    }

    public string TimeText { get; }

    public string EventText { get; }

    public string AlarmIdText { get; }

    public string SeverityText { get; }

    public string DetailText { get; }
}
