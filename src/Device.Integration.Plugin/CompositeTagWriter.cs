using Device.Contracts.Common;
using Device.Contracts.Tags;

namespace Device.Integration.Plugin;

public sealed class CompositeTagWriter : ITagWriter
{
    private readonly ITagWriter _legacyWriter;
    private readonly GenericTagBridge _bridge;
    private readonly IReadOnlyCollection<string> _ownedTagIds;

    public CompositeTagWriter(
        ITagWriter legacyWriter,
        GenericTagBridge bridge,
        IReadOnlyCollection<string>? ownedTagIds = null)
    {
        _legacyWriter = legacyWriter ?? throw new ArgumentNullException(nameof(legacyWriter));
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        _ownedTagIds = ownedTagIds ?? bridge.PropertyTagIds;
    }

    public Task<DeviceResult> WriteAsync(string tagId, object? value, CancellationToken cancellationToken) =>
        _ownedTagIds.Contains(tagId, StringComparer.OrdinalIgnoreCase)
            ? _bridge.WriteAsync(tagId, value, cancellationToken)
            : _legacyWriter.WriteAsync(tagId, value, cancellationToken);
}
