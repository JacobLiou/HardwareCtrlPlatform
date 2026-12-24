using System.Text.Json;
using System.Text.Json.Serialization;

namespace Device.Plugin.Contracts;

public enum ActionSideEffect
{
    ReadOnly,
    StateChange,
    PhysicalMotion
}

public enum RetrySafety
{
    NotAllowed,
    BeforeDispatchOnly,
    Allowed
}

public enum PropertyAccess
{
    Read,
    Write,
    ReadWrite
}

public sealed record UiHints(
    string? Group = null,
    string? Editor = null,
    string? Format = null,
    int? Order = null);

public sealed record ConnectionParameterDescriptor(
    string Name,
    string DisplayName,
    ValueSchema Schema,
    bool Required = false,
    bool Secret = false,
    JsonElement? DefaultValue = null,
    string? Description = null,
    UiHints? Ui = null);

public sealed record ConnectionDescriptor(
    IReadOnlyList<ConnectionParameterDescriptor> Parameters);

public sealed record ActionDescriptor(
    string Id,
    string DisplayName,
    ValueSchema Input,
    ValueSchema Output,
    [property: JsonRequired] ActionSideEffect SideEffect,
    RetrySafety RetrySafety = RetrySafety.NotAllowed,
    bool SupportsCancellation = false,
    int? SuggestedTimeoutMs = null,
    string? Description = null,
    UiHints? Ui = null);

public sealed record PropertyActionBinding(
    string ActionId,
    JsonElement? FixedArguments = null,
    string? ValuePath = null);

public sealed record PropertyDescriptor(
    string Id,
    string DisplayName,
    ValueSchema Value,
    PropertyAccess Access = PropertyAccess.Read,
    bool Subscribable = false,
    int? RecommendedPollMs = null,
    string? Description = null,
    UiHints? Ui = null,
    PropertyActionBinding? Read = null,
    PropertyActionBinding? Write = null);

public sealed record EventDescriptor(
    string Id,
    string DisplayName,
    ValueSchema Payload,
    string? Description = null);

public sealed record DriverCapabilityDocument(
    string ContractVersion,
    string DriverId,
    string DriverVersion,
    ConnectionDescriptor Connection,
    IReadOnlyList<ActionDescriptor> Actions,
    IReadOnlyList<PropertyDescriptor> Properties,
    IReadOnlyList<EventDescriptor> Events);
