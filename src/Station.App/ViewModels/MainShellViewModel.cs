using CommunityToolkit.Mvvm.ComponentModel;

namespace Station.App.ViewModels;

/// <summary>Root shell holding navigation and the Station/Devices/Plugin/Sessions workspaces.</summary>
public partial class MainShellViewModel : ObservableObject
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
        NavigationItems =
        [
            new StationNavigationItem(StationPage.Station, "Station", "Run, alarms and traces", "S"),
            new StationNavigationItem(StationPage.Devices, "Devices", "Legacy device controls", "D"),
            new StationNavigationItem(StationPage.PluginDebug, "Plugin Debug", "Descriptive driver workspace", "P"),
            new StationNavigationItem(StationPage.Sessions, "Sessions", "Run history and measurements", "H")
        ];
        SelectedNavigation = NavigationItems[0];
    }

    public MainViewModel Station { get; }

    public DeviceDebugViewModel Devices { get; }

    public SessionHistoryViewModel SessionHistory { get; }

    public PluginDebugViewModel? PluginDebug { get; }

    public IReadOnlyList<StationNavigationItem> NavigationItems { get; }

    [ObservableProperty]
    private StationNavigationItem? _selectedNavigation;

    [ObservableProperty]
    private StationPage _selectedPage = StationPage.Station;

    partial void OnSelectedNavigationChanged(StationNavigationItem? value)
    {
        SelectedPage = value?.Page ?? StationPage.Station;
    }
}
