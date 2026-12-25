using Microsoft.Extensions.Logging;
using Station.Workflow;

namespace Station.Flow;

public sealed class FlowStationWorkflow : StationWorkflowBase
{
    private readonly FlowRuntime _runtime;
    private readonly ExecutionPlan _plan;
    private readonly Func<Guid, FlowRunContext>? _contextFactory;

    public FlowStationWorkflow(
        FlowRuntime runtime,
        ExecutionPlan plan,
        Func<Guid, FlowRunContext>? contextFactory = null,
        WorkflowRunOptions? options = null,
        IEnumerable<IWorkflowInterlock>? interlocks = null,
        ILogger? logger = null)
        : base(options, interlocks, logger)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _contextFactory = contextFactory;
    }

    public FlowRunResult? LastResult { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var context = _contextFactory?.Invoke(RunId) ?? FlowRunContext.ForPlan(_plan, RunId);
        LastResult = await _runtime.RunAsync(_plan, context, Steps, cancellationToken).ConfigureAwait(false);
        if (LastResult.Status == FlowRunStatus.Failed)
        {
            throw new FlowRuntimeException(LastResult.Error ?? "Flow execution failed.");
        }

        if (LastResult.Status == FlowRunStatus.Cancelled)
        {
            throw new OperationCanceledException("Flow run was cancelled.");
        }
    }
}

public sealed class FlowRuntimeException(string message) : Exception(message);
