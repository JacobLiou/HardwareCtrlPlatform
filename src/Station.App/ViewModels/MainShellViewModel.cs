namespace Station.App.ViewModels;

/// <summary>Root shell holding Station + Devices debug + Plugin debug + Sessions history tabs.</summary>
public sealed class MainShellViewModel
{
    public MainShellViewModel(
        MainViewModel station,
        DeviceDebugViewModel devices,
        SessionHistoryViewModel sessionHistory,
        PluginDebugViewModel? pluginDebug = null)
    {
        Station = station;
        Devices = devices;
        SessionHistory = sessionHistory;
        PluginDebug = pluginDebug;
    }

    public MainViewModel Station { get; }

    public DeviceDebugViewModel Devices { get; }

    public SessionHistoryViewModel SessionHistory { get; }

    public PluginDebugViewModel? PluginDebug { get; }
}
