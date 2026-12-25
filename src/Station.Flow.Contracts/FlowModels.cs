using System.Text.Json;
using Device.Plugin.Contracts;

namespace Station.Flow.Contracts;

public enum FlowNodeKind
{
    Start,
    End,
    Action,
    Data,
    Condition,
    Wait,
    Parallel,
    Interlock,
    SubFlow
}

public enum FlowBindingSource
{
    Literal,
    Recipe,
    Tag,
    Event,
    NodeOutput,
    Context,
    SecretRef
}

public enum FlowBindingConversion
{
    None,
    ToString,
    ToNumber,
    ToBoolean,
    Json
}

public enum FlowConditionOperator
{
    Equals,
    NotEquals,
    GreaterThan,
    LessThan,
    GreaterOrEqual,
    LessOrEqual,
    IsTrue,
    IsFalse,
    IsNull,
    NotNull
}

public enum FlowDataOperation
{
    Assign,
    Convert,
    Select,
    Add,
    Subtract,
    Multiply,
    Divide,
    ToString,
    ToNumber
}

public enum StationTagAccess
{
    Read,
    Write,
    ReadWrite
}

public enum AlarmRuleKind
{
    Threshold,
    Quality
}

public enum AlarmRuleComparator
{
    Above,
    Below,
    Outside
}

public enum AlarmRuleSeverity
{
    Warning,
    Error
}

public sealed record FlowBinding(
    string TargetPath,
    FlowBindingSource Source,
    string? SourceNodeId = null,
    string? SourcePath = null,
    JsonElement? Value = null,
    JsonElement? DefaultValue = null,
    bool Required = true,
    ValueSchema? Schema = null,
    FlowBindingConversion Conversion = FlowBindingConversion.None);

public sealed record FlowCondition(
    FlowConditionOperator Operator,
    FlowBinding Left,
    FlowBinding? Right = null);

public sealed record FlowCompensation(
    string DeviceAlias,
    string ActionId,
    IReadOnlyList<FlowBinding>? InputBindings = null,
    int? TimeoutMs = null,
    bool OnFailure = true,
    bool OnCancel = false,
    bool OnUnknown = false);

public sealed record FlowNode(
    string NodeId,
    FlowNodeKind Kind,
    string? DeviceAlias = null,
    string? ActionId = null,
    JsonElement? Input = null,
    IReadOnlyList<FlowBinding>? InputBindings = null,
    IReadOnlyDictionary<string, string>? OutputBindings = null,
    string? NextNodeId = null,
    IReadOnlyList<string>? DependsOn = null,
    string? TrueNextNodeId = null,
    string? FalseNextNodeId = null,
    FlowCondition? Condition = null,
    FlowDataOperation? Operation = null,
    int? DurationMs = null,
    int? TimeoutMs = null,
    string? ResourceKey = null,
    bool ContinueOnError = false,
    string? FlowId = null,
    string? FlowVersion = null,
    FlowCompensation? Compensation = null,
    IReadOnlyList<string>? BranchNodeIds = null)
{
    public IReadOnlyList<FlowBinding> Bindings => InputBindings ?? [];
    public IReadOnlyDictionary<string, string> Outputs => OutputBindings ?? new Dictionary<string, string>();
    public IReadOnlyList<string> Dependencies => DependsOn ?? [];
    public IReadOnlyList<string> Branches => BranchNodeIds ?? [];
}

public sealed record FlowDefinition(
    string FlowId,
    string Version,
    string EntryNodeId,
    IReadOnlyList<FlowNode> Nodes,
    string? DisplayName = null,
    string? Description = null,
    string SchemaVersion = FlowContractVersion.Current,
    IReadOnlyDictionary<string, string>? Metadata = null);

public sealed record DeviceAliasBinding(
    string Alias,
    string DeviceInstanceId,
    string? Description = null,
    string? SemanticProfile = null);

public sealed record DriverPackageLock(
    string DriverId,
    string DriverVersion,
    string ContractVersion,
    string ManifestSha256);

public sealed record SecretReference(
    string Name,
    string Provider,
    string Reference);

public sealed record StationInstanceDefinition(
    string InstanceId,
    string DriverId,
    string DriverVersion,
    string? ResourceKey = null,
    IReadOnlyDictionary<string, JsonElement?>? ConnectionValues = null,
    IReadOnlyDictionary<string, string>? SecretReferences = null,
    IReadOnlyList<string>? SecretParameters = null);

public sealed record StationTagDefinition(
    string TagId,
    string PropertyId,
    StationTagAccess Access = StationTagAccess.Read,
    int? PeriodMs = null,
    int? StaleAfterMs = null,
    string? Unit = null,
    string? ValuePath = null);

public sealed record AlarmRuleDefinition(
    string AlarmId,
    string SourceTagId,
    AlarmRuleKind Kind = AlarmRuleKind.Quality,
    AlarmRuleComparator Comparator = AlarmRuleComparator.Above,
    double? Low = null,
    double? High = null,
    AlarmRuleSeverity Severity = AlarmRuleSeverity.Warning,
    string? Message = null,
    bool Latching = true,
    bool BlocksStart = true);

public sealed record RecipeDefinition(
    string RecipeId,
    string Version,
    IReadOnlyDictionary<string, ValueSchema> Parameters,
    IReadOnlyDictionary<string, JsonElement?>? Defaults = null,
    string? DisplayName = null);

public sealed record ViewDefinition(
    string ViewId,
    string Kind,
    string Title,
    string? Target = null);

public sealed record StationBundle(
    string StationId,
    string Version,
    string DisplayName,
    IReadOnlyList<DriverPackageLock> DriverPackages,
    IReadOnlyList<StationInstanceDefinition> Instances,
    IReadOnlyList<FlowDefinition> Flows,
    IReadOnlyList<DeviceAliasBinding>? Aliases = null,
    IReadOnlyList<StationTagDefinition>? Tags = null,
    IReadOnlyList<AlarmRuleDefinition>? Alarms = null,
    IReadOnlyList<RecipeDefinition>? Recipes = null,
    IReadOnlyList<ViewDefinition>? Views = null,
    IReadOnlyList<SecretReference>? Secrets = null,
    string PackageRoot = "drivers",
    string SchemaVersion = FlowContractVersion.Current)
{
    public IReadOnlyList<DeviceAliasBinding> AliasBindings => Aliases ?? [];
    public IReadOnlyList<StationTagDefinition> TagDefinitions => Tags ?? [];
    public IReadOnlyList<AlarmRuleDefinition> AlarmDefinitions => Alarms ?? [];
    public IReadOnlyList<RecipeDefinition> RecipeDefinitions => Recipes ?? [];
    public IReadOnlyList<ViewDefinition> ViewDefinitions => Views ?? [];
    public IReadOnlyList<SecretReference> SecretDefinitions => Secrets ?? [];
}
