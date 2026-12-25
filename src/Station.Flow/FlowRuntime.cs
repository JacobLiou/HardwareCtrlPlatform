using System.Globalization;
using System.Text.Json;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.Flow.Contracts;
using Station.Workflow;

namespace Station.Flow;

public sealed class FlowRuntime
{
    private readonly GenericInvoker _invoker;
    private readonly Func<ResolvedDeviceBinding, IDriverEndpoint> _endpointResolver;

    public FlowRuntime(
        GenericInvoker invoker,
        Func<ResolvedDeviceBinding, IDriverEndpoint> endpointResolver)
    {
        _invoker = invoker ?? throw new ArgumentNullException(nameof(invoker));
        _endpointResolver = endpointResolver ?? throw new ArgumentNullException(nameof(endpointResolver));
    }

    public event Action<FlowNodeTrace>? NodeTraceChanged;

    public async Task<FlowRunResult> RunAsync(
        ExecutionPlan plan,
        FlowRunContext context,
        WorkflowStepRunner? steps = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(context);
        if (!string.Equals(plan.PlanHash, context.PlanHash, StringComparison.Ordinal))
        {
            return Failure(plan, context, "ExecutionPlan hash does not match RunContext.");
        }

        if (plan.Nodes.Any(node => node.Kind == FlowNodeKind.Parallel))
        {
            return Failure(plan, context, "Parallel nodes are not supported by Flow Runtime v0.1.");
        }

        if (plan.Nodes.Any(node => node.Kind == FlowNodeKind.SubFlow))
        {
            return Failure(plan, context, "SubFlow nodes are not supported by Flow Runtime v0.1.");
        }

        var traces = plan.Nodes.ToDictionary(
            node => node.NodeId,
            PendingTrace,
            StringComparer.OrdinalIgnoreCase);
        var status = FlowRunStatus.Succeeded;
        string? error = null;
        var current = plan.EntryNodeId;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (!string.IsNullOrWhiteSpace(current))
        {
            if (!visited.Add(current))
            {
                status = FlowRunStatus.Failed;
                error = $"Flow reached node '{current}' more than once.";
                break;
            }

            var node = plan.Nodes.First(item => string.Equals(item.NodeId, current, StringComparison.OrdinalIgnoreCase));
            var started = DateTimeOffset.UtcNow;
            NodeExecutionResult result;
            try
            {
                result = await ExecuteNodeAsync(node, context, steps, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var timedOut = !cancellationToken.IsCancellationRequested && node.TimeoutMs is not null;
                result = new NodeExecutionResult(
                    CompleteTrace(
                        node,
                        timedOut ? FlowNodeStatus.Failed : FlowNodeStatus.Cancelled,
                        started,
                        context,
                        timedOut ? "Step timed out before completion." : "Cancelled",
                        timedOut ? "Timeout" : "Cancelled",
                        completion: timedOut ? CompletionCertainty.Unknown : CompletionCertainty.Certain),
                    null);
            }
            catch (Exception ex)
            {
                result = new NodeExecutionResult(
                    CompleteTrace(node, FlowNodeStatus.Failed, started, context, ex.Message, ex.GetType().Name),
                    null);
            }

            traces[node.NodeId] = result.Trace;
            NodeTraceChanged?.Invoke(result.Trace);
            if (result.Trace.Status == FlowNodeStatus.Cancelled)
            {
                status = FlowRunStatus.Cancelled;
                error = result.Trace.ErrorMessage ?? "Flow cancelled.";
                break;
            }

            if (result.Trace.Status == FlowNodeStatus.Failed)
            {
                status = FlowRunStatus.Failed;
                error = result.Trace.ErrorMessage;
                break;
            }

            current = result.NextNodeId;
            if (node.Kind == FlowNodeKind.End)
            {
                break;
            }
        }

        var completed = DateTimeOffset.UtcNow;
        foreach (var pair in traces.Where(pair => pair.Value.Status == FlowNodeStatus.Pending))
        {
            traces[pair.Key] = pair.Value with
            {
                Status = FlowNodeStatus.Skipped,
                CompletedAtUtc = completed,
                ErrorMessage = "Not executed because the selected path ended before this node."
            };
        }

        var runTrace = new FlowRunTrace(
            context.RunId,
            plan.PlanHash,
            plan.FlowId,
            plan.FlowVersion,
            status,
            context.StartedAtUtc,
            completed,
            traces.Values.OrderBy(trace => trace.Order).ToArray(),
            context.SanitizeMessage(error));
        return new FlowRunResult(
            status,
            runTrace,
            new Dictionary<string, JsonElement?>(context.Variables, StringComparer.OrdinalIgnoreCase),
            context.SanitizeMessage(error));
    }

    private async Task<NodeExecutionResult> ExecuteNodeAsync(
        ExecutionNode node,
        FlowRunContext context,
        WorkflowStepRunner? steps,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        NodeTraceChanged?.Invoke(StartTrace(node, FlowNodeStatus.Running, started));
        switch (node.Kind)
        {
            case FlowNodeKind.Start:
            case FlowNodeKind.Interlock:
                return new NodeExecutionResult(CompleteTrace(node, FlowNodeStatus.Succeeded, started, context), node.NextNodeId);
            case FlowNodeKind.End:
                return new NodeExecutionResult(CompleteTrace(node, FlowNodeStatus.Succeeded, started, context), null);
            case FlowNodeKind.Action:
                return await ExecuteActionAsync(node, context, steps, cancellationToken).ConfigureAwait(false);
            case FlowNodeKind.Data:
                return ExecuteData(node, context);
            case FlowNodeKind.Condition:
                return ExecuteCondition(node, context);
            case FlowNodeKind.Wait:
                await Task.Delay(node.DurationMs!.Value, cancellationToken).ConfigureAwait(false);
                return new NodeExecutionResult(CompleteTrace(node, FlowNodeStatus.Succeeded, started, context), node.NextNodeId);
            default:
                throw new NotSupportedException($"Node kind '{node.Kind}' is not supported by Flow Runtime v0.1.");
        }
    }

    private async Task<NodeExecutionResult> ExecuteActionAsync(
        ExecutionNode node,
        FlowRunContext context,
        WorkflowStepRunner? steps,
        CancellationToken cancellationToken)
    {
        var action = node.Action!;
        var device = node.Device!;
        var started = DateTimeOffset.UtcNow;
        var arguments = BuildArguments(node, context);
        var inputErrors = FlowSchemaValidator.Validate(arguments, action.Input, $"node '{node.NodeId}' input");
        if (inputErrors.Count > 0)
        {
            return new NodeExecutionResult(
                CompleteTrace(node, FlowNodeStatus.Failed, started, context, string.Join("; ", inputErrors), "InvalidArgument"),
                null);
        }

        var requestId = $"{context.RunId:N}-{node.Order}-{Guid.NewGuid():N}";
        var timeoutMs = node.TimeoutMs ?? action.SuggestedTimeoutMs ?? 5000;
        var deadlineUtc = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        var request = new InvokeRequest(
            requestId,
            device.InstanceId,
            action.ActionId,
            arguments,
            new InvocationContext(
                InvocationCallerKind.Flow,
                node.ResourceKey,
                RunId: context.RunId,
                NodeId: node.NodeId,
                DeviceAlias: device.Alias,
                Actor: context.Actor),
            deadlineUtc);
        InvocationResult? result = null;
        var attempt = 0;
        try
        {
            if (steps is null)
            {
                attempt = 1;
                result = await _invoker.InvokeAsync(request, _endpointResolver(device), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await steps.RunAsync(
                    node.NodeId,
                    async stepCancellationToken =>
                    {
                        attempt++;
                        result = await _invoker.InvokeAsync(request, _endpointResolver(device), stepCancellationToken).ConfigureAwait(false);
                        if (ShouldRetry(result, action))
                        {
                            throw new RetryableFlowNodeException(result.Error?.Message ?? "Retryable Action failure.");
                        }
                    },
                    new WorkflowStepOptions
                    {
                        Timeout = TimeSpan.FromMilliseconds(timeoutMs),
                        MaxAttempts = action.RetrySafety == RetrySafety.NotAllowed ? 1 : 2
                    },
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new NodeExecutionResult(
                CompleteTrace(
                    node,
                    FlowNodeStatus.Failed,
                    started,
                    context,
                    "Step timed out before completion.",
                    "Timeout",
                    attempt,
                    CompletionCertainty.Unknown),
                null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new NodeExecutionResult(
                CompleteTrace(
                    node,
                    FlowNodeStatus.Failed,
                    started,
                    context,
                    result?.Error?.Message ?? ex.Message,
                    result?.Error?.Code.ToString() ?? (ex is TimeoutException ? "Timeout" : ex.GetType().Name),
                    attempt,
                    result?.Completion ?? (ex is TimeoutException ? CompletionCertainty.Unknown : CompletionCertainty.Certain)),
                null);
        }

        if (result!.Status == InvocationStatus.Succeeded)
        {
            var outputErrors = FlowSchemaValidator.Validate(result.Output, action.Output, $"node '{node.NodeId}' output");
            if (outputErrors.Count > 0)
            {
                return new NodeExecutionResult(
                    CompleteTrace(node, FlowNodeStatus.Failed, started, context, string.Join("; ", outputErrors), "InvalidOutput", attempt),
                    null);
            }

            context.SetNodeOutput(node.NodeId, result.Output);
            foreach (var output in node.OutputBindings)
            {
                context.SetVariable(output.Value, GetPath(result.Output, output.Key));
            }

            return new NodeExecutionResult(
                CompleteTrace(node, FlowNodeStatus.Succeeded, started, context, result: result, attempt: attempt, inputText: Format(arguments)),
                node.NextNodeId);
        }

        var stepTimedOut = !cancellationToken.IsCancellationRequested &&
            result.Error?.Code is InvocationErrorCode.Cancelled or InvocationErrorCode.Timeout;
        var status = result.Status == InvocationStatus.Cancelled && !stepTimedOut ? FlowNodeStatus.Cancelled : FlowNodeStatus.Failed;
        return new NodeExecutionResult(
            CompleteTrace(
                node,
                status,
                started,
                context,
                stepTimedOut ? "Step timed out before completion." : result.Error?.Message,
                result: result,
                attempt: attempt,
                errorCode: stepTimedOut ? "Timeout" : result.Error?.Code.ToString(),
                completion: stepTimedOut ? CompletionCertainty.Unknown : result.Completion),
            null);
    }

    private NodeExecutionResult ExecuteData(ExecutionNode node, FlowRunContext context)
    {
        var started = DateTimeOffset.UtcNow;
        var values = node.InputBindings.Select(binding => ResolveBinding(binding, context)).ToArray();
        JsonElement? output = node.Operation switch
        {
            FlowDataOperation.Assign or FlowDataOperation.Select => values.FirstOrDefault() ?? node.Input,
            FlowDataOperation.Convert => ConvertValue(values.FirstOrDefault(), node.InputBindings[0].Conversion),
            FlowDataOperation.ToString => ConvertValue(values.FirstOrDefault(), FlowBindingConversion.ToString),
            FlowDataOperation.ToNumber => ConvertValue(values.FirstOrDefault(), FlowBindingConversion.ToNumber),
            FlowDataOperation.Add or FlowDataOperation.Subtract or FlowDataOperation.Multiply or FlowDataOperation.Divide =>
                Arithmetic(node.Operation.Value, values),
            _ => throw new NotSupportedException($"Data operation '{node.Operation}' is not supported.")
        };
        context.SetNodeOutput(node.NodeId, output);
        foreach (var binding in node.OutputBindings)
        {
            context.SetVariable(binding.Value, output);
        }

        return new NodeExecutionResult(
            CompleteTrace(node, FlowNodeStatus.Succeeded, started, context, outputText: Format(output)),
            node.NextNodeId);
    }

    private NodeExecutionResult ExecuteCondition(ExecutionNode node, FlowRunContext context)
    {
        var started = DateTimeOffset.UtcNow;
        var condition = node.Condition!;
        var left = ResolveBinding(condition.Left, context);
        var right = condition.Right is null ? null : ResolveBinding(condition.Right, context);
        var matched = Evaluate(condition.Operator, left, right);
        return new NodeExecutionResult(
            CompleteTrace(node, FlowNodeStatus.Succeeded, started, context, outputText: matched ? "true" : "false"),
            matched ? node.TrueNextNodeId : node.FalseNextNodeId);
    }

    private static bool ShouldRetry(InvocationResult result, ResolvedActionDescriptor action) =>
        result.Status == InvocationStatus.Failed &&
        result.Completion == CompletionCertainty.Certain &&
        (action.RetrySafety == RetrySafety.Allowed ||
            action.RetrySafety == RetrySafety.BeforeDispatchOnly &&
            result.Error?.Code is InvocationErrorCode.Offline or InvocationErrorCode.HostUnavailable);

    private static JsonElement BuildArguments(ExecutionNode node, FlowRunContext context)
    {
        var arguments = new Dictionary<string, JsonElement?>(StringComparer.OrdinalIgnoreCase);
        if (node.Input is { ValueKind: JsonValueKind.Object } input)
        {
            foreach (var property in input.EnumerateObject())
            {
                arguments[property.Name] = property.Value;
            }
        }

        foreach (var binding in node.InputBindings)
        {
            SetPath(arguments, binding.TargetPath, ResolveBinding(binding, context));
        }

        return JsonSerializer.SerializeToElement(arguments, FlowJson.Options);
    }

    private static JsonElement? ResolveBinding(ResolvedBinding binding, FlowRunContext context)
    {
        JsonElement? value = binding.Source switch
        {
            FlowBindingSource.Literal => binding.Value,
            FlowBindingSource.Recipe => Get(context.Recipe, binding.SourcePath),
            FlowBindingSource.Tag => Get(context.Tags, binding.SourcePath),
            FlowBindingSource.Event => Get(context.Events, binding.SourcePath),
            FlowBindingSource.Context => Get(context.Variables, binding.SourcePath),
            FlowBindingSource.SecretRef => GetSecret(context.Secrets, binding.SourcePath),
            FlowBindingSource.NodeOutput => GetNodeOutput(context, binding.SourceNodeId, binding.SourcePath),
            _ => null
        };
        if (value is null && binding.DefaultValue is not null)
        {
            value = binding.DefaultValue;
        }

        if (value is null && binding.Required)
        {
            throw new InvalidOperationException($"Required binding '{binding.TargetPath}' has no value.");
        }

        return ConvertValue(value, binding.Conversion);
    }

    private static JsonElement? ConvertValue(JsonElement? value, FlowBindingConversion conversion)
    {
        if (value is null)
        {
            return null;
        }

        return conversion switch
        {
            FlowBindingConversion.None or FlowBindingConversion.Json => value,
            FlowBindingConversion.ToString => JsonSerializer.SerializeToElement(value.Value.ToString()),
            FlowBindingConversion.ToNumber => JsonSerializer.SerializeToElement(Number(value)),
            FlowBindingConversion.ToBoolean => JsonSerializer.SerializeToElement(Boolean(value)),
            _ => throw new NotSupportedException($"Conversion '{conversion}' is not supported.")
        };
    }

    private static JsonElement Arithmetic(FlowDataOperation operation, IReadOnlyList<JsonElement?> values)
    {
        if (values.Count < 2)
        {
            throw new InvalidOperationException("Arithmetic Data nodes require at least two input bindings.");
        }

        var result = Number(values[0]);
        foreach (var value in values.Skip(1))
        {
            var next = Number(value);
            result = operation switch
            {
                FlowDataOperation.Add => result + next,
                FlowDataOperation.Subtract => result - next,
                FlowDataOperation.Multiply => result * next,
                FlowDataOperation.Divide when next == 0 => throw new DivideByZeroException(),
                FlowDataOperation.Divide => result / next,
                _ => result
            };
        }

        return JsonSerializer.SerializeToElement(result);
    }

    private static bool Evaluate(FlowConditionOperator operation, JsonElement? left, JsonElement? right) => operation switch
    {
        FlowConditionOperator.Equals => Equal(left, right),
        FlowConditionOperator.NotEquals => !Equal(left, right),
        FlowConditionOperator.GreaterThan => Number(left) > Number(right),
        FlowConditionOperator.LessThan => Number(left) < Number(right),
        FlowConditionOperator.GreaterOrEqual => Number(left) >= Number(right),
        FlowConditionOperator.LessOrEqual => Number(left) <= Number(right),
        FlowConditionOperator.IsTrue => Boolean(left),
        FlowConditionOperator.IsFalse => !Boolean(left),
        FlowConditionOperator.IsNull => left is null || left.Value.ValueKind == JsonValueKind.Null,
        FlowConditionOperator.NotNull => left is not null && left.Value.ValueKind != JsonValueKind.Null,
        _ => false
    };

    private static bool Equal(JsonElement? left, JsonElement? right)
    {
        if (left is null || right is null)
        {
            return left is null == right is null;
        }

        if (left.Value.ValueKind == JsonValueKind.Number && right.Value.ValueKind == JsonValueKind.Number)
        {
            return left.Value.GetDouble() == right.Value.GetDouble();
        }

        return left.Value.ToString() == right.Value.ToString();
    }

    private static double Number(JsonElement? value)
    {
        if (value is null)
        {
            throw new InvalidOperationException("A numeric value is required.");
        }

        return value.Value.ValueKind == JsonValueKind.Number
            ? value.Value.GetDouble()
            : double.Parse(value.Value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static bool Boolean(JsonElement? value)
    {
        if (value is null)
        {
            throw new InvalidOperationException("A boolean value is required.");
        }

        return value.Value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.Value.GetBoolean()
            : bool.Parse(value.Value.ToString());
    }

    private static JsonElement? Get(IReadOnlyDictionary<string, JsonElement?> values, string? key) =>
        key is not null && values.TryGetValue(key, out var value) ? value : null;

    private static JsonElement? GetSecret(IReadOnlyDictionary<string, string> values, string? key) =>
        key is not null && values.TryGetValue(key, out var value)
            ? JsonSerializer.SerializeToElement(value)
            : null;

    private static JsonElement? GetNodeOutput(FlowRunContext context, string? nodeId, string? path) =>
        nodeId is not null && context.TryGetNodeOutput(nodeId, out var output) ? GetPath(output, path) : null;

    private static JsonElement? GetPath(JsonElement? value, string? path)
    {
        if (value is null || string.IsNullOrWhiteSpace(path))
        {
            return value;
        }

        var current = value;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current is null || current.Value.ValueKind != JsonValueKind.Object ||
                !current.Value.TryGetProperty(segment, out var next))
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    private static void SetPath(Dictionary<string, JsonElement?> values, string path, JsonElement? value)
    {
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            throw new InvalidOperationException("Binding TargetPath cannot be empty.");
        }

        var current = values;
        for (var index = 0; index < segments.Length - 1; index++)
        {
            var segment = segments[index];
            Dictionary<string, JsonElement?> child;
            if (current.TryGetValue(segment, out var existing) && existing is { ValueKind: JsonValueKind.Object })
            {
                child = existing.Value.EnumerateObject().ToDictionary(property => property.Name, property => (JsonElement?)property.Value, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                child = new Dictionary<string, JsonElement?>(StringComparer.OrdinalIgnoreCase);
            }

            current[segment] = JsonSerializer.SerializeToElement(child, FlowJson.Options);
            current = child;
        }

        current[segments[^1]] = value;
    }

    private static FlowNodeTrace PendingTrace(ExecutionNode node) => StartTrace(node, FlowNodeStatus.Pending, DateTimeOffset.MinValue);

    private static FlowNodeTrace StartTrace(ExecutionNode node, FlowNodeStatus status, DateTimeOffset started) =>
        new(
            Guid.Empty,
            node.NodeId,
            node.Order,
            node.Kind,
            status,
            node.Action?.ActionId,
            node.Device?.InstanceId,
            node.Device?.DriverId,
            node.Device?.DriverVersion,
            node.ResourceKey,
            null,
            started,
            null,
            0,
            null,
            null,
            null,
            null);

    private static FlowNodeTrace CompleteTrace(
        ExecutionNode node,
        FlowNodeStatus status,
        DateTimeOffset started,
        FlowRunContext context,
        string? error = null,
        string? errorCode = null,
        int attempt = 1,
        CompletionCertainty completion = CompletionCertainty.Certain,
        InvocationResult? result = null,
        string? outputText = null,
        string? inputText = null)
    {
        var completed = DateTimeOffset.UtcNow;
        return new FlowNodeTrace(
            context.RunId,
            node.NodeId,
            node.Order,
            node.Kind,
            status,
            node.Action?.ActionId,
            node.Device?.InstanceId,
            node.Device?.DriverId,
            node.Device?.DriverVersion,
            node.ResourceKey,
            result?.RequestId,
            started,
            completed,
            (completed - started).TotalMilliseconds,
            context.SanitizeMessage(inputText ?? (result is null ? null : Format(result.Output))),
            context.SanitizeMessage(outputText ?? Format(result?.Output)),
            errorCode ?? result?.Error?.Code.ToString(),
            context.SanitizeMessage(error ?? result?.Error?.Message ?? result?.DriverDiagnostic),
            attempt,
            result?.Completion ?? completion);
    }

    private FlowRunResult Failure(ExecutionPlan plan, FlowRunContext context, string error)
    {
        var completed = DateTimeOffset.UtcNow;
        var nodes = plan.Nodes.Select(node => StartTrace(node, FlowNodeStatus.Skipped, completed) with
        {
            RunId = context.RunId,
            CompletedAtUtc = completed,
            ErrorMessage = error
        }).ToArray();
        var trace = new FlowRunTrace(
            context.RunId,
            plan.PlanHash,
            plan.FlowId,
            plan.FlowVersion,
            FlowRunStatus.Failed,
            context.StartedAtUtc,
            completed,
            nodes,
            error);
        return new FlowRunResult(FlowRunStatus.Failed, trace, new Dictionary<string, JsonElement?>(), error);
    }

    private static string Format(JsonElement? value) =>
        value is null ? string.Empty : JsonSerializer.Serialize(value.Value, FlowJson.Options);

    private sealed record NodeExecutionResult(FlowNodeTrace Trace, string? NextNodeId);

    private sealed class RetryableFlowNodeException(string message) : Exception(message);
}
