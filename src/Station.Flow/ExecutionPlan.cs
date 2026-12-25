using System.Text.Json;
using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Flow;

public static class ExecutionPlanVersion
{
    public const string Current = "0.1";
}

public sealed record ResolvedDeviceBinding(
    string Alias,
    string InstanceId,
    string DriverId,
    string DriverVersion,
    string ResourceKey,
    string ManifestSha256,
    string? SemanticProfile = null);

public sealed record ResolvedActionDescriptor(
    string ActionId,
    ActionSideEffect SideEffect,
    ValueSchema Input,
    ValueSchema Output,
    int? SuggestedTimeoutMs,
    RetrySafety RetrySafety);

public sealed record ResolvedBinding(
    string TargetPath,
    FlowBindingSource Source,
    string? SourceNodeId,
    string? SourcePath,
    JsonElement? Value,
    JsonElement? DefaultValue,
    bool Required,
    ValueSchema? SourceSchema,
    ValueSchema? TargetSchema,
    FlowBindingConversion Conversion);

public sealed record ResolvedCompensation(
    ResolvedDeviceBinding Device,
    ResolvedActionDescriptor Action,
    IReadOnlyList<ResolvedBinding> InputBindings,
    int? TimeoutMs,
    bool OnFailure,
    bool OnCancel,
    bool OnUnknown);

public sealed record ResolvedCondition(
    FlowConditionOperator Operator,
    ResolvedBinding Left,
    ResolvedBinding? Right = null);

public sealed record ResolvedRecipe(
    string RecipeId,
    string Version,
    IReadOnlyDictionary<string, ValueSchema> Parameters,
    IReadOnlyDictionary<string, JsonElement?> Defaults);

public sealed record ExecutionNode(
    int Order,
    string NodeId,
    FlowNodeKind Kind,
    ResolvedDeviceBinding? Device,
    ResolvedActionDescriptor? Action,
    JsonElement? Input,
    IReadOnlyList<ResolvedBinding> InputBindings,
    IReadOnlyDictionary<string, string> OutputBindings,
    string? NextNodeId,
    IReadOnlyList<string> DependsOn,
    string? TrueNextNodeId,
    string? FalseNextNodeId,
    ResolvedCondition? Condition,
    FlowDataOperation? Operation,
    int? DurationMs,
    int? TimeoutMs,
    string? ResourceKey,
    bool ContinueOnError,
    string? SubFlowId,
    string? SubFlowVersion,
    ResolvedCompensation? Compensation = null,
    IReadOnlyList<string>? BranchNodeIds = null,
    bool ResourceLockDeclared = false);

public sealed record ExecutionPlan(
    string StationId,
    string StationBundleVersion,
    string FlowId,
    string FlowVersion,
    string EntryNodeId,
    IReadOnlyList<ExecutionNode> Nodes,
    IReadOnlyDictionary<string, ResolvedDeviceBinding> Aliases,
    IReadOnlyList<DriverPackageLock> DriverPackages,
    IReadOnlyDictionary<string, ResolvedRecipe> Recipes,
    string PlanHash,
    string SchemaVersion = ExecutionPlanVersion.Current);
