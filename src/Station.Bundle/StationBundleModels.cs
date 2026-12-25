using Device.Plugin.Contracts;
using Station.Flow;
using Station.Flow.Contracts;

namespace Station.Bundle;

public enum StationBundleHistoryAction
{
    Published,
    Activated,
    RolledBack
}

public sealed record StationBundlePublication(
    string StationId,
    string Version,
    string BundlePath,
    string BundleSha256,
    IReadOnlyDictionary<string, string> PlanHashes,
    DateTimeOffset PublishedAtUtc,
    string Actor,
    IReadOnlyList<string>? Warnings = null);

public sealed record StationBundleCompatibilityReport(
    string StationId,
    string Version,
    string BundleSha256,
    IReadOnlyList<DriverPackageLock> DriverPackages,
    IReadOnlyDictionary<string, string> PlanHashes,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string>? Warnings = null)
{
    public bool Compatible => Errors.Count == 0;
}

public sealed record StationBundleActiveRelease(
    string StationId,
    string Version,
    string BundleSha256,
    DateTimeOffset ActivatedAtUtc,
    string Actor,
    string? RollbackOfVersion = null);

public sealed record StationBundleHistoryEntry(
    DateTimeOffset TimestampUtc,
    StationBundleHistoryAction Action,
    string StationId,
    string Version,
    string Actor,
    string BundleSha256,
    string? RollbackOfVersion = null);

public interface IStationBundleStore
{
    Task<StationBundlePublication> PublishAsync(
        StationBundle bundle,
        Func<string, string, DriverCapabilityDocument?> resolveDriver,
        string actor,
        CancellationToken cancellationToken = default);

    Task<StationBundlePublication> ActivateAsync(
        string stationId,
        string version,
        string actor,
        CancellationToken cancellationToken = default);

    Task<StationBundlePublication> RollbackAsync(
        string stationId,
        string targetVersion,
        string actor,
        CancellationToken cancellationToken = default);

    Task<StationBundle?> GetAsync(
        string stationId,
        string version,
        CancellationToken cancellationToken = default);

    Task<StationBundle?> GetActiveAsync(
        string stationId,
        CancellationToken cancellationToken = default);

    Task<StationBundleActiveRelease?> GetActiveReleaseAsync(
        string stationId,
        CancellationToken cancellationToken = default);

    Task<StationBundleCompatibilityReport> GetCompatibilityReportAsync(
        string stationId,
        string version,
        CancellationToken cancellationToken = default);

    Task<ExecutionPlan?> GetExecutionPlanAsync(
        string stationId,
        string bundleVersion,
        string flowId,
        string flowVersion,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StationBundlePublication>> ListAsync(
        string stationId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StationBundleHistoryEntry>> ReadHistoryAsync(
        string stationId,
        CancellationToken cancellationToken = default);
}
