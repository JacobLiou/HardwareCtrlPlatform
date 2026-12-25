using Device.Plugin.Contracts;
using Station.Bundle;
using Station.Flow.Contracts;

namespace Station.App.Production;

public static class StationBundleBootstrapper
{
    public static async Task<StationBundleActiveRelease> EnsureActiveAsync(
        IStationBundleStore store,
        string defaultBundlePath,
        Func<string, string, DriverCapabilityDocument?> resolveDriver,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var stationId = FlowContractLoader.LoadBundle(defaultBundlePath).StationId;
        var active = await store.GetActiveReleaseAsync(stationId, cancellationToken);
        if (active is not null)
        {
            return active;
        }

        var bundle = FlowContractLoader.LoadBundle(defaultBundlePath);
        await store.PublishAsync(bundle, resolveDriver, actor, cancellationToken);
        await store.ActivateAsync(bundle.StationId, bundle.Version, actor, cancellationToken);
        return (await store.GetActiveReleaseAsync(stationId, cancellationToken))!;
    }
}
