using Microsoft.Extensions.Logging;
using Station.Flow.Contracts;
using Station.Security;
using Station.Workflow;

namespace Station.Flow;

public sealed class FlowStationWorkflow : StationWorkflowBase
{
    private readonly FlowRuntime _runtime;
    private readonly ExecutionPlan _plan;
    private readonly Func<Guid, FlowRunContext>? _contextFactory;
    private readonly IReadOnlyDictionary<string, SecretReference>? _secretDefinitions;
    private readonly ISecretResolver? _secretResolver;
    private readonly string? _actor;

    public FlowStationWorkflow(
        FlowRuntime runtime,
        ExecutionPlan plan,
        Func<Guid, FlowRunContext>? contextFactory = null,
        WorkflowRunOptions? options = null,
        IEnumerable<IWorkflowInterlock>? interlocks = null,
        ILogger? logger = null,
        IReadOnlyDictionary<string, SecretReference>? secretDefinitions = null,
        ISecretResolver? secretResolver = null,
        string? actor = null)
        : base(options, interlocks, logger)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _contextFactory = contextFactory;
        _secretDefinitions = secretDefinitions;
        _secretResolver = secretResolver;
        _actor = actor;
    }

    public FlowRunResult? LastResult { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var context = _contextFactory?.Invoke(RunId) ?? FlowRunContext.ForPlan(_plan, RunId, actor: _actor);
        if (_secretResolver is not null)
        {
            await ResolveSecretsAsync(context, cancellationToken);
        }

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

    private async Task ResolveSecretsAsync(FlowRunContext context, CancellationToken cancellationToken)
    {
        var bindings = _plan.Nodes.SelectMany(node => node.InputBindings
            .Concat(node.Compensation?.InputBindings ?? [])
            .Where(binding => binding.Source == FlowBindingSource.SecretRef && binding.SourcePath is not null)
            .Select(binding => (Name: binding.SourcePath!, InstanceId: node.Device?.InstanceId ?? "station")));
        var visited = new HashSet<(string Name, string InstanceId)>();
        foreach (var binding in bindings)
        {
            if (!visited.Add(binding) || _secretDefinitions?.TryGetValue(binding.Name, out var reference) != true)
            {
                continue;
            }

            var actor = new OperatorIdentity(context.Actor, context.Actor, OperatorRole.Operator);
            var value = await _secretResolver!.ResolveAsync(reference!, binding.InstanceId, actor, cancellationToken);
            context.SetSecret(binding.Name, value);
        }
    }
}

public sealed class FlowRuntimeException(string message) : Exception(message);
