namespace Device.Contracts.Tags;

public sealed record TagPollingExclusions(IReadOnlyCollection<string> TagIds)
{
    public bool Contains(string tagId) =>
        TagIds.Contains(tagId, StringComparer.OrdinalIgnoreCase);
}
