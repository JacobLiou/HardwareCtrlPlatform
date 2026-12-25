namespace Station.Bundle;

public sealed class StationBundleCompatibilityException : InvalidOperationException
{
    public StationBundleCompatibilityException(IEnumerable<string> errors)
        : base("Station Bundle semantic compatibility validation failed: " + string.Join("; ", errors))
    {
        Errors = errors.ToArray();
    }

    public IReadOnlyList<string> Errors { get; }
}
