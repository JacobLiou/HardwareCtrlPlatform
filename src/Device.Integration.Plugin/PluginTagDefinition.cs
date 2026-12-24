using Device.Contracts.Tags;

namespace Device.Integration.Plugin;

public sealed record PluginTagDefinition(
    string TagId,
    string PropertyId,
    TagAccess Access = TagAccess.Read,
    int? PeriodMs = null,
    int? StaleAfterMs = null,
    int? TimeoutMs = null,
    string? Unit = null,
    bool SupersedeLegacy = false,
    string? ValuePath = null);

public sealed record PluginEventTagDefinition(
    string TagId,
    string EventId,
    string? ValuePath = null,
    string? Unit = null,
    bool SupersedeLegacy = false);

public sealed record PluginTagBridgeOptions(
    IReadOnlyList<PluginTagDefinition> Tags,
    IReadOnlyList<PluginEventTagDefinition> Events)
{
    public IReadOnlyCollection<string> SupersededLegacyTagIds => Tags
        .Where(tag => tag.SupersedeLegacy)
        .Select(tag => tag.TagId)
        .Concat(Events.Where(tag => tag.SupersedeLegacy).Select(tag => tag.TagId))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
}
