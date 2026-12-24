using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Driver.Sdk;

public enum SdkDeviceState
{
    Offline,
    Online,
    Fault
}

public sealed record SdkDriverLifecycleResult(
    bool Success,
    SdkDeviceState State,
    string? Message = null)
{
    public static SdkDriverLifecycleResult Connected(string? message = null) =>
        new(true, SdkDeviceState.Online, message);

    public static SdkDriverLifecycleResult Disconnected(string? message = null) =>
        new(true, SdkDeviceState.Offline, message);

    public static SdkDriverLifecycleResult Failed(SdkDeviceState state, string message) =>
        new(false, state, message);
}

public sealed record SdkDriverHealthSnapshot(
    SdkDeviceState State,
    bool IsHealthy,
    string? Message,
    DateTimeOffset CheckedAtUtc);

public sealed record SdkDriverInstance(
    string InstanceId,
    string DriverId,
    string DriverVersion,
    string ResourceKey,
    IReadOnlyDictionary<string, JsonElement?>? ConnectionValues = null,
    IReadOnlyDictionary<string, string>? SecretReferences = null,
    string? DeviceModel = null);

public interface IDriverImplementation
{
    Task<SdkDriverLifecycleResult> ConnectAsync(
        SdkDriverInstance instance,
        CancellationToken cancellationToken);

    Task<SdkDriverLifecycleResult> DisconnectAsync(
        SdkDriverInstance instance,
        CancellationToken cancellationToken);

    Task<SdkDriverHealthSnapshot> GetHealthAsync(
        SdkDriverInstance instance,
        CancellationToken cancellationToken);

    Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        SdkDriverInstance instance,
        CancellationToken cancellationToken);

    Task<InvocationResult> CancelAsync(
        CancelInvocationRequest request,
        SdkDriverInstance instance,
        CancellationToken cancellationToken);

    IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(
        SdkDriverInstance instance,
        IReadOnlyCollection<string> eventIds,
        CancellationToken cancellationToken);
}

public sealed record SdkDriverHostOptions(
    string PipeName,
    string DriverId,
    string DriverVersion,
    string ContractVersion = PluginContractVersion.Current,
    string ProtocolVersion = DriverProtocol.CurrentVersion);
