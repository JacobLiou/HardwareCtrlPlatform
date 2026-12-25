namespace Station.App.ViewModels;

public enum StationPage
{
    Station,
    Production,
    Studio,
    Devices,
    PluginDebug,
    Sessions
}

public sealed record StationNavigationItem(
    StationPage Page,
    string Title,
    string Subtitle,
    string Glyph);
