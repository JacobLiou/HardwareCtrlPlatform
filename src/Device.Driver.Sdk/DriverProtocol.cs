using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.DriverHost;

public static class DriverProtocol
{
    public const string CurrentVersion = "0.1";
    public const string Handshake = "handshake";
    public const string Connect = "connect";
    public const string Disconnect = "disconnect";
    public const string Health = "health";
    public const string Invoke = "invoke";
    public const string Cancel = "cancel";
    public const string Subscribe = "subscribe";
    public const string Subscribed = "subscribed";
    public const string Event = "event";
    public const string Heartbeat = "heartbeat";
    public const string LifecycleResult = "lifecycleResult";
    public const string HealthResult = "healthResult";
    public const string InvocationResult = "invocationResult";
    public const string Error = "error";
    public const string Shutdown = "shutdown";
}

public sealed record DriverHandshake(
    string ProtocolVersion,
    string ContractVersion,
    string DriverId,
    string DriverVersion);

public sealed record DriverWireMessage(
    string MessageId,
    string Kind,
    JsonElement? Payload = null,
    string? Error = null);

public sealed record DriverInstanceRequest(string DeviceInstanceId);

public sealed record DriverSubscriptionRequest(
    string DeviceInstanceId,
    IReadOnlyCollection<string> EventIds);

public class DriverTransportException : Exception
{
    public DriverTransportException(
        string message,
        bool wasDispatched,
        bool remoteError = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        WasDispatched = wasDispatched;
        RemoteError = remoteError;
    }

    public bool WasDispatched { get; }
    public bool RemoteError { get; }
}
