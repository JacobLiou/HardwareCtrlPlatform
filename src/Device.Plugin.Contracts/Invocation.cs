using System.Text.Json;
using System.Text.Json.Serialization;

namespace Device.Plugin.Contracts;

public enum InvocationCallerKind
{
    Debug,
    Flow,
    Tag,
    Api
}

public enum InvocationStatus
{
    Succeeded,
    Failed,
    Cancelled,
    TimedOut,
    Indeterminate
}

public enum CompletionCertainty
{
    Certain,
    Unknown
}

public enum InvocationErrorCode
{
    InvalidArgument,
    InvalidOutput,
    NotFound,
    Offline,
    Busy,
    Timeout,
    Cancelled,
    NotSupported,
    DriverError,
    CommunicationError,
    HostUnavailable,
    UnexpectedError
}

public sealed record InvocationContext(
    [property: JsonRequired] InvocationCallerKind Caller,
    string? ResourceKey = null,
    Guid? RunId = null,
    string? NodeId = null,
    string? Actor = null,
    string? DeviceAlias = null,
    [property: JsonIgnore] IReadOnlyDictionary<string, string>? SecretValues = null);

public sealed record InvokeRequest(
    string RequestId,
    string DeviceInstanceId,
    string ActionId,
    JsonElement Arguments,
    InvocationContext Context,
    DateTimeOffset? DeadlineUtc = null);

public sealed record CancelInvocationRequest(string RequestId);

public sealed record PropertyReadRequest(
    string RequestId,
    string DeviceInstanceId,
    string PropertyId,
    InvocationContext Context,
    DateTimeOffset? DeadlineUtc = null);

public sealed record PropertyWriteRequest(
    string RequestId,
    string DeviceInstanceId,
    string PropertyId,
    JsonElement Value,
    InvocationContext Context,
    DateTimeOffset? DeadlineUtc = null);

public sealed record InvocationError(
    InvocationErrorCode Code,
    string Message,
    string? DriverCode = null,
    string? DriverMessage = null);

public sealed record InvocationResult(
    string RequestId,
    [property: JsonRequired] InvocationStatus Status,
    [property: JsonRequired] CompletionCertainty Completion,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    JsonElement? Output = null,
    InvocationError? Error = null,
    string? DriverDiagnostic = null)
{
    public TimeSpan Duration => CompletedAtUtc - StartedAtUtc;

    public static InvocationResult Succeeded(
        string requestId,
        JsonElement? output,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        string? driverDiagnostic = null) =>
        new(requestId, InvocationStatus.Succeeded, CompletionCertainty.Certain,
            startedAtUtc, completedAtUtc, output, null, driverDiagnostic);

    public static InvocationResult Failed(
        string requestId,
        InvocationError error,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        string? driverDiagnostic = null) =>
        new(requestId, InvocationStatus.Failed, CompletionCertainty.Certain,
            startedAtUtc, completedAtUtc, null, error, driverDiagnostic);

    public static InvocationResult Cancelled(
        string requestId,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        string? driverDiagnostic = null) =>
        new(requestId, InvocationStatus.Cancelled, CompletionCertainty.Certain,
            startedAtUtc, completedAtUtc, null,
            new InvocationError(InvocationErrorCode.Cancelled, "The driver confirmed cancellation."),
            driverDiagnostic);

    public static InvocationResult TimedOut(
        string requestId,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        string? driverDiagnostic = null) =>
        new(requestId, InvocationStatus.TimedOut, CompletionCertainty.Unknown,
            startedAtUtc, completedAtUtc, null,
            new InvocationError(InvocationErrorCode.Timeout, "The platform stopped waiting; device completion is unknown."),
            driverDiagnostic);

    public static InvocationResult Indeterminate(
        string requestId,
        InvocationError error,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        string? driverDiagnostic = null) =>
        new(requestId, InvocationStatus.Indeterminate, CompletionCertainty.Unknown,
            startedAtUtc, completedAtUtc, null, error, driverDiagnostic);
}

public sealed record DriverEventEnvelope(
    string DeviceInstanceId,
    string EventId,
    JsonElement Payload,
    DateTimeOffset OccurredAtUtc,
    long? Sequence = null);
