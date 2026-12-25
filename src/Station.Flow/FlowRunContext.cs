using System.Collections.Concurrent;
using System.Text.Json;
using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Flow;

public sealed class FlowRunContext
{
    private readonly ConcurrentDictionary<string, JsonElement?> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, JsonElement?> _nodeOutputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _secrets = new(StringComparer.OrdinalIgnoreCase);

    public FlowRunContext(
        string planHash,
        Guid? runId = null,
        IReadOnlyDictionary<string, JsonElement?>? recipe = null,
        IReadOnlyDictionary<string, JsonElement?>? tags = null,
        IReadOnlyDictionary<string, JsonElement?>? events = null,
        IReadOnlyDictionary<string, string>? secrets = null,
        string? actor = null)
    {
        PlanHash = planHash;
        RunId = runId ?? Guid.NewGuid();
        Recipe = recipe ?? new Dictionary<string, JsonElement?>();
        Tags = tags ?? new Dictionary<string, JsonElement?>();
        Events = events ?? new Dictionary<string, JsonElement?>();
        foreach (var secret in secrets ?? new Dictionary<string, string>())
        {
            _secrets[secret.Key] = secret.Value;
        }

        Actor = actor ?? "flow-runtime";
        StartedAtUtc = DateTimeOffset.UtcNow;
    }

    public Guid RunId { get; }
    public string PlanHash { get; }
    public IReadOnlyDictionary<string, JsonElement?> Recipe { get; }
    public IReadOnlyDictionary<string, JsonElement?> Tags { get; }
    public IReadOnlyDictionary<string, JsonElement?> Events { get; }
    public IReadOnlyDictionary<string, string> Secrets => new Dictionary<string, string>(_secrets, StringComparer.OrdinalIgnoreCase);
    public string Actor { get; }
    public DateTimeOffset StartedAtUtc { get; }
    public IReadOnlyDictionary<string, JsonElement?> Variables => new Dictionary<string, JsonElement?>(_variables, StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, JsonElement?> NodeOutputs => new Dictionary<string, JsonElement?>(_nodeOutputs, StringComparer.OrdinalIgnoreCase);

    public static FlowRunContext ForPlan(
        ExecutionPlan plan,
        Guid? runId = null,
        IReadOnlyDictionary<string, JsonElement?>? recipe = null,
        string? actor = null) =>
        new(
            plan.PlanHash,
            runId,
            recipe ?? plan.Recipes.Values
                .SelectMany(item => item.Defaults)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            actor: actor);

    public void SetVariable(string name, JsonElement? value) => _variables[name] = value;

    public void SetSecret(string name, string value) => _secrets[name] = value;

    public void SetNodeOutput(string nodeId, JsonElement? value) => _nodeOutputs[nodeId] = value;

    public bool TryGetNodeOutput(string nodeId, out JsonElement? value) => _nodeOutputs.TryGetValue(nodeId, out value);

    public string SanitizeMessage(string? message)
    {
        var sanitized = message ?? string.Empty;
        foreach (var secret in Secrets.Values.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            sanitized = sanitized.Replace(secret, "***", StringComparison.OrdinalIgnoreCase);
        }

        return sanitized;
    }
}

public enum FlowNodeStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Skipped
}

public enum FlowRunStatus
{
    Succeeded,
    Failed,
    Cancelled
}

public sealed record FlowNodeTrace(
    Guid RunId,
    string NodeId,
    int Order,
    FlowNodeKind Kind,
    FlowNodeStatus Status,
    string? ActionId,
    string? DeviceInstanceId,
    string? DriverId,
    string? DriverVersion,
    string? ResourceKey,
    string? RequestId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    double DurationMs,
    string? InputText,
    string? OutputText,
    string? ErrorCode,
    string? ErrorMessage,
    int Attempt = 1,
    CompletionCertainty Completion = CompletionCertainty.Certain,
    string? CompensationStatus = null,
    string? CompensationRequestId = null,
    string? CompensationError = null,
    string? ParentNodeId = null);

public sealed record FlowRunTrace(
    Guid RunId,
    string PlanHash,
    string FlowId,
    string FlowVersion,
    FlowRunStatus Status,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    IReadOnlyList<FlowNodeTrace> Nodes,
    string? Error);

public sealed record FlowRunResult(
    FlowRunStatus Status,
    FlowRunTrace Trace,
    IReadOnlyDictionary<string, JsonElement?> Variables,
    string? Error);
