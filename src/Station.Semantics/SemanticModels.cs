using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Semantics;

public sealed record SemanticActionDefinition(
    string SemanticId,
    ValueSchema Input,
    ValueSchema Output,
    ActionSideEffect SideEffect,
    RetrySafety RetrySafety,
    string? Description = null,
    bool Standard = true);

public sealed record SemanticPropertyDefinition(
    string SemanticId,
    ValueSchema Value,
    PropertyAccess Access,
    string? Description = null,
    bool Standard = true);

public sealed record SemanticEventDefinition(
    string SemanticId,
    ValueSchema Payload,
    string? Description = null,
    bool Standard = true);

public sealed record SemanticErrorMapping(
    string Code,
    string Meaning,
    bool Retryable,
    bool Unknown);

public sealed record SemanticProfileDefinition(
    string ProfileId,
    string Version,
    string DisplayName,
    string ReferenceDriverId,
    string ReferenceDriverVersion,
    IReadOnlyList<SemanticActionDefinition> Actions,
    IReadOnlyList<SemanticPropertyDefinition> Properties,
    IReadOnlyList<SemanticEventDefinition> Events,
    IReadOnlyList<SemanticErrorMapping> Errors,
    string? Description = null);

public sealed record SemanticDriverMapping(
    string DriverId,
    string DriverVersion,
    string ProfileId,
    string ProfileVersion,
    IReadOnlyDictionary<string, string> Actions,
    IReadOnlyDictionary<string, string> Properties,
    IReadOnlyDictionary<string, string> Events,
    IReadOnlyDictionary<string, InvocationErrorCode> Errors,
    IReadOnlyDictionary<string, FlowBindingConversion>? Conversions = null,
    IReadOnlyList<string>? PrivateActions = null)
{
    public IReadOnlyDictionary<string, FlowBindingConversion> ConversionMap => Conversions ?? new Dictionary<string, FlowBindingConversion>();
    public IReadOnlyList<string> PrivateActionIds => PrivateActions ?? [];
}

public sealed record SemanticCompatibilityReport(
    string ProfileId,
    string DriverId,
    string DriverVersion,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> PrivateExtensions)
{
    public bool Compatible => Errors.Count == 0;
}

public sealed record SemanticBundleValidationResult(
    IReadOnlyList<SemanticCompatibilityReport> Reports,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool Compatible => Errors.Count == 0;
}

public sealed record DeviceReplacementPlan(
    string Alias,
    string FromInstanceId,
    string ToInstanceId,
    string SemanticProfile,
    string FlowStructureHash,
    string UpdatedFlowStructureHash,
    StationBundle? UpdatedBundle,
    SemanticCompatibilityReport CompatibilityReport,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool CanApply => Errors.Count == 0 && UpdatedBundle is not null;
}
