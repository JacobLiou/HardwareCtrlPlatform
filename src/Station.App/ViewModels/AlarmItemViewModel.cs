using CommunityToolkit.Mvvm.ComponentModel;
using Station.Shell;

namespace Station.App.ViewModels;

/// <summary>UI projection of one active alarm row (engine stays MVVM-free).</summary>
public partial class AlarmItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _alarmId = "";

    /// <summary>Id + message + trigger detail, one line for the list.</summary>
    [ObservableProperty]
    private string _displayText = "";

    [ObservableProperty]
    private string _severityText = "";

    [ObservableProperty]
    private string _triggeredText = "";

    [ObservableProperty]
    private string _ackText = "";

    [ObservableProperty]
    private ShellStatus _severityLight = ShellStatus.Warning;

    [ObservableProperty]
    private bool _canAck;
}
