namespace Station.Bundle;

public sealed class StationBundleVersionConflictException : InvalidOperationException
{
    public StationBundleVersionConflictException(string stationId, string version)
        : base($"Station Bundle '{stationId}@{version}' already exists with a different hash.")
    {
        StationId = stationId;
        Version = version;
    }

    public string StationId { get; }
    public string Version { get; }
}
