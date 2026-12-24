using Device.Contracts.Tags;
using Device.Integration.Plugin;
using Microsoft.Extensions.Configuration;

namespace Station.App.Plugin;

public static class PluginTagBridgeConfiguration
{
    public static PluginTagBridgeOptions Read(IConfiguration configuration)
    {
        var tags = configuration.GetSection("Plugin:Tags").GetChildren()
            .Select(section => new PluginTagDefinition(
                section["TagId"] ?? string.Empty,
                section["PropertyId"] ?? string.Empty,
                ReadAccess(section["Access"]),
                ReadInt(section["PeriodMs"]),
                ReadInt(section["StaleAfterMs"]),
                ReadInt(section["TimeoutMs"]),
                section["Unit"],
                ReadBool(section["SupersedeLegacy"]),
                section["ValuePath"]))
            .ToArray();
        var events = configuration.GetSection("Plugin:Events").GetChildren()
            .Select(section => new PluginEventTagDefinition(
                section["TagId"] ?? string.Empty,
                section["EventId"] ?? string.Empty,
                section["ValuePath"],
                section["Unit"],
                ReadBool(section["SupersedeLegacy"])))
            .ToArray();
        return new PluginTagBridgeOptions(tags, events);
    }

    private static TagAccess ReadAccess(string? value) => value?.ToLowerInvariant() switch
    {
        null or "read" => TagAccess.Read,
        "write" => TagAccess.Write,
        "readwrite" => TagAccess.ReadWrite,
        _ => throw new InvalidOperationException($"Unknown Plugin tag Access '{value}'.")
    };

    private static int? ReadInt(string? value) =>
        int.TryParse(value, out var result) ? result : null;

    private static bool ReadBool(string? value) =>
        bool.TryParse(value, out var result) && result;
}
