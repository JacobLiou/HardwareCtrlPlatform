namespace Station.App.ViewModels;

/// <summary>Root shell holding Station + Devices debug + Sessions history tabs.</summary>
public sealed class MainShellViewModel
{
    public MainShellViewModel(
        MainViewModel station,
        DeviceDebugViewModel devices,
        SessionHistoryViewModel sessionHistory)
    {
        Station = station;
        Devices = devices;
        SessionHistory = sessionHistory;
    }

    public MainViewModel Station { get; }

    public DeviceDebugViewModel Devices { get; }

    public SessionHistoryViewModel SessionHistory { get; }
}
