using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Station.Session;
using Station.Workflow;
using Station.Flow.Contracts;

namespace Station.Flow;

public static class FlowSessionRecordFactory
{
    public static SessionRecorder CreateRecorder(
        FlowStationWorkflow workflow,
        ISessionStore store,
        IOptions<SessionOptions> options,
        ExecutionPlan plan,
        ILogger<SessionRecorder>? logger = null)
    {
        var recorder = new SessionRecorder(workflow, store, options, logger);
        recorder.StepRecordsProvider = trace => BuildSteps(workflow.LastResult, trace);
        recorder.ContextProvider = () => BuildContext(plan);
        return recorder;
    }

    private static IReadOnlyList<SessionStepRecord> BuildSteps(
        FlowRunResult? result,
        WorkflowRunTrace trace)
    {
        if (result is null)
        {
            return trace.Steps.Select(step => new SessionStepRecord(
                step.Name,
                step.Status.ToString(),
                step.Attempt,
                step.MaxAttempts,
                step.StartedAtUtc,
                step.Duration?.TotalMilliseconds,
                step.Error)).ToArray();
        }

        return result.Trace.Nodes.Select(node => new SessionStepRecord(
            node.NodeId,
            node.Status.ToString(),
            node.Attempt,
            Math.Max(1, node.Attempt),
            node.StartedAtUtc == DateTimeOffset.MinValue ? null : node.StartedAtUtc,
            node.DurationMs,
            node.ErrorMessage,
            node.NodeId,
            node.ActionId,
            node.DriverId,
            node.DriverVersion,
            node.RequestId,
            node.Completion.ToString(),
            node.InputText,
            node.OutputText,
            node.ResourceKey,
            node.ParentNodeId,
            node.CompensationStatus,
            node.CompensationRequestId,
            node.CompensationError)).ToArray();
    }

    private static IReadOnlyDictionary<string, string> BuildContext(ExecutionPlan plan)
    {
        var context = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["flow.id"] = plan.FlowId,
            ["flow.version"] = plan.FlowVersion,
            ["flow.planHash"] = plan.PlanHash,
            ["station.bundle.version"] = plan.StationBundleVersion
        };
        foreach (var alias in plan.Aliases.Values)
        {
            context[$"device.{alias.Alias}.instanceId"] = alias.InstanceId;
            context[$"driver.{alias.Alias}.id"] = alias.DriverId;
            context[$"driver.{alias.Alias}.version"] = alias.DriverVersion;
        }

        foreach (var recipe in plan.Recipes.Values)
        {
            context[$"recipe.{recipe.RecipeId}.version"] = recipe.Version;
        }

        foreach (var node in plan.Nodes.Where(node => node.Kind == FlowNodeKind.SubFlow))
        {
            context[$"flow.{node.NodeId}.subflow.id"] = node.SubFlowId ?? string.Empty;
            context[$"flow.{node.NodeId}.subflow.version"] = node.SubFlowVersion ?? string.Empty;
        }

        return context;
    }
}
