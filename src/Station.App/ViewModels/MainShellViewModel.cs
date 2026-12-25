using CommunityToolkit.Mvvm.ComponentModel;
using Station.App.Production;

namespace Station.App.ViewModels;

/// <summary>Root shell holding navigation and the Station/Devices/Plugin/Sessions workspaces.</summary>
public partial class MainShellViewModel : ObservableObject
{
    public MainShellViewModel(
        MainViewModel station,
        DeviceDebugViewModel devices,
        SessionHistoryViewModel sessionHistory,
        PluginDebugViewModel? pluginDebug = null,
        ProductionStationViewModel? production = null,
        StationStudioViewModel? studio = null)
    {
        Station = station;
        Devices = devices;
        SessionHistory = sessionHistory;
        PluginDebug = pluginDebug;
        Production = production;
        Studio = studio;
        NavigationItems =
        [
            new StationNavigationItem(StationPage.Station, "Station", "Run, alarms and traces", "S"),
            new StationNavigationItem(StationPage.Devices, "Devices", "Legacy device controls", "D"),
            new StationNavigationItem(StationPage.PluginDebug, "Plugin Debug", "Descriptive driver workspace", "P"),
            new StationNavigationItem(StationPage.Sessions, "Sessions", "Run history and measurements", "H"),
            new StationNavigationItem(StationPage.Production, "Production", "Active station runtime", "R"),
            new StationNavigationItem(StationPage.Studio, "Studio", "Bundle and flow editor", "E")
        ];
        SelectedNavigation = NavigationItems[0];
    }

    public MainViewModel Station { get; }

    public DeviceDebugViewModel Devices { get; }

    public SessionHistoryViewModel SessionHistory { get; }

    public PluginDebugViewModel? PluginDebug { get; }
    public ProductionStationViewModel? Production { get; }
    public StationStudioViewModel? Studio { get; }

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
