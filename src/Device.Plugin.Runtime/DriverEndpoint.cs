using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public sealed record DriverLifecycleResult(
    bool Success,
    DeviceInstanceState State,
    string? Message = null)
{
    public static DriverLifecycleResult Connected(string? message = null) =>
        new(true, DeviceInstanceState.Online, message);

    public static DriverLifecycleResult Disconnected(string? message = null) =>
        new(true, DeviceInstanceState.Offline, message);

    public static DriverLifecycleResult Failed(DeviceInstanceState state, string message) =>
        new(false, state, message);
}

public sealed record DriverHealthSnapshot(
    DeviceInstanceState State,
    bool IsHealthy,
    string? Message,
    DateTimeOffset CheckedAtUtc);

public interface IDriverEndpoint
{
    Task<DriverLifecycleResult> ConnectAsync(
        DeviceInstance instance,
        CancellationToken cancellationToken);

    Task<DriverLifecycleResult> DisconnectAsync(
        DeviceInstance instance,
        CancellationToken cancellationToken);

    Task<DriverHealthSnapshot> GetHealthAsync(
        DeviceInstance instance,
        CancellationToken cancellationToken);

    Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        DeviceInstance instance,
        CancellationToken cancellationToken);

    Task<InvocationResult> CancelAsync(
        CancelInvocationRequest request,
        DeviceInstance instance,
        CancellationToken cancellationToken);

    IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(
        DeviceInstance instance,
        IReadOnlyCollection<string> eventIds,
        CancellationToken cancellationToken);
}

public interface IConformanceEndpointController
{
    void ReturnInvalidOutputOnce();
    void DelayNextInvocation(TimeSpan delay);
    void ConfirmCancellationOnNextInvocation();
}
