using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public sealed class GenericInvoker
{
    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement.Clone();

    private readonly DeviceInstanceRegistry _instances;
    private readonly ResourceScheduler _scheduler;
    private readonly IControlOperationAuditor _auditor;

    public GenericInvoker(
        DeviceInstanceRegistry instances,
        ResourceScheduler scheduler,
        IControlOperationAuditor auditor)
    {
        _instances = instances ?? throw new ArgumentNullException(nameof(instances));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _auditor = auditor ?? throw new ArgumentNullException(nameof(auditor));
    }

    public async Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        IDriverEndpoint endpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(endpoint);
        if (string.IsNullOrWhiteSpace(request.RequestId))
        {
            request = request with { RequestId = Guid.NewGuid().ToString("N") };
        }

        var startedAtUtc = DateTimeOffset.UtcNow;
        DeviceInstance instance;
        try
        {
            instance = _instances.GetRequired(request.DeviceInstanceId);
        }
        catch (KeyNotFoundException ex)
        {
            return Failure(request.RequestId, InvocationErrorCode.NotFound, ex.Message, startedAtUtc);
        }

        ActionDescriptor action;
        try
        {
            action = instance.Package.Contract.GetAction(request.ActionId);
        }
        catch (KeyNotFoundException ex)
        {
            return Complete(request, instance,
                Failure(request.RequestId, InvocationErrorCode.NotSupported, ex.Message, startedAtUtc));
        }

        var argumentErrors = ValueSchemaValidator.ValidateValue(request.Arguments, action.Input, "arguments");
        if (argumentErrors.Count > 0)
        {
            return Complete(request, instance, Failure(
                request.RequestId,
                InvocationErrorCode.InvalidArgument,
                string.Join("; ", argumentErrors),
                startedAtUtc));
        }

        var resourceKey = request.Context.ResourceKey ?? instance.Definition.EffectiveResourceKey;
        var ownerId = CreateOwnerId(request);
        try
        {
            var remaining = Remaining(request, action, startedAtUtc, startedAtUtc);
            if (remaining <= TimeSpan.Zero)
            {
                return Complete(request, instance, Failure(
                    request.RequestId,
                    InvocationErrorCode.Timeout,
                    "The invocation deadline elapsed before dispatch.",
                    startedAtUtc));
            }

            using var lease = await _scheduler.AcquireAsync(
                new ResourceLeaseRequest(
                    resourceKey,
                    ownerId,
                    request.Context.Caller,
                    request.RequestId,
                    remaining),
                cancellationToken).ConfigureAwait(false);

            remaining = Remaining(request, action, startedAtUtc, DateTimeOffset.UtcNow);
            if (remaining <= TimeSpan.Zero)
            {
                return Complete(request, instance, Failure(
                    request.RequestId,
                    InvocationErrorCode.Timeout,
                    "The invocation deadline elapsed before dispatch.",
                    startedAtUtc));
            }

            using var dispatchCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (remaining is { } timeout)
            {
                dispatchCts.CancelAfter(timeout);
            }

            Task<InvocationResult> endpointTask;
            try
            {
                endpointTask = endpoint.InvokeAsync(request, instance, dispatchCts.Token);
            }
            catch (Exception ex)
            {
                return Complete(request, instance, InvocationResult.Indeterminate(
                    request.RequestId,
                    new InvocationError(
                        InvocationErrorCode.UnexpectedError,
                        $"The endpoint failed before a result was received: {ex.Message}"),
                    startedAtUtc,
                    DateTimeOffset.UtcNow));
            }

            InvocationResult result;
            try
            {
                result = await endpointTask.WaitAsync(dispatchCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var confirmed = await endpointTask.WaitAsync(
                        TimeSpan.FromMilliseconds(100),
                        CancellationToken.None).ConfigureAwait(false);
                    result = confirmed.Status == InvocationStatus.Cancelled
                        ? confirmed
                        : InvocationResult.Indeterminate(
                            request.RequestId,
                            new InvocationError(
                                InvocationErrorCode.Cancelled,
                                "Cancellation was requested after dispatch; device completion is unknown."),
                            startedAtUtc,
                            DateTimeOffset.UtcNow);
                }
                catch
                {
                    result = InvocationResult.Indeterminate(
                        request.RequestId,
                        new InvocationError(
                            InvocationErrorCode.Cancelled,
                            "Cancellation was requested after dispatch; device completion is unknown."),
                        startedAtUtc,
                        DateTimeOffset.UtcNow);
                }
            }
            catch (OperationCanceledException)
            {
                result = InvocationResult.TimedOut(
                    request.RequestId,
                    startedAtUtc,
                    DateTimeOffset.UtcNow);
            }
            catch (Exception ex)
            {
                result = InvocationResult.Indeterminate(
                    request.RequestId,
                    new InvocationError(
                        InvocationErrorCode.UnexpectedError,
                        $"The endpoint failed after dispatch: {ex.Message}"),
                    startedAtUtc,
                    DateTimeOffset.UtcNow);
            }

            return Complete(request, instance, result, action);
        }
        catch (ResourceBusyException ex)
        {
            return Complete(request, instance, Failure(
                request.RequestId,
                InvocationErrorCode.Busy,
                ex.Message,
                startedAtUtc));
        }
        catch (OperationCanceledException)
        {
            return Complete(request, instance, new InvocationResult(
                request.RequestId,
                InvocationStatus.Cancelled,
                CompletionCertainty.Certain,
                startedAtUtc,
                DateTimeOffset.UtcNow,
                null,
                new InvocationError(
                    InvocationErrorCode.Cancelled,
                    "The invocation was cancelled before dispatch.")));
        }
    }

    public async Task<InvocationResult> ReadPropertyAsync(
        PropertyReadRequest request,
        IDriverEndpoint endpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(endpoint);
        var instance = _instances.GetRequired(request.DeviceInstanceId);
        var property = instance.Package.Contract.GetProperty(request.PropertyId);
        var binding = property.Read;
        var actionRequest = new InvokeRequest(
            string.IsNullOrWhiteSpace(request.RequestId) ? Guid.NewGuid().ToString("N") : request.RequestId,
            request.DeviceInstanceId,
            binding?.ActionId ?? property.Id,
            binding?.FixedArguments ?? EmptyObject,
            request.Context,
            request.DeadlineUtc);
        if (binding is null)
        {
            return Complete(actionRequest, instance, Failure(
                actionRequest.RequestId,
                InvocationErrorCode.NotSupported,
                $"Property '{property.Id}' does not declare a read binding.",
                DateTimeOffset.UtcNow));
        }

        var result = await InvokeAsync(actionRequest, endpoint, cancellationToken);
        if (result.Status != InvocationStatus.Succeeded || binding.ValuePath is null)
        {
            return result;
        }

        if (!TryGetValuePath(result.Output, binding.ValuePath, out var value))
        {
            return Complete(actionRequest, instance, Failure(
                actionRequest.RequestId,
                InvocationErrorCode.InvalidOutput,
                $"Property output path '{binding.ValuePath}' was not present in action result.",
                DateTimeOffset.UtcNow));
        }

        return result with { Output = value };
    }

    public async Task<InvocationResult> WritePropertyAsync(
        PropertyWriteRequest request,
        IDriverEndpoint endpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(endpoint);
        var instance = _instances.GetRequired(request.DeviceInstanceId);
        var property = instance.Package.Contract.GetProperty(request.PropertyId);
        var binding = property.Write;
        var actionRequest = new InvokeRequest(
            string.IsNullOrWhiteSpace(request.RequestId) ? Guid.NewGuid().ToString("N") : request.RequestId,
            request.DeviceInstanceId,
            binding?.ActionId ?? property.Id,
            EmptyObject,
            request.Context,
            request.DeadlineUtc);
        if (binding is null)
        {
            return Complete(actionRequest, instance, Failure(
                actionRequest.RequestId,
                InvocationErrorCode.NotSupported,
                $"Property '{property.Id}' does not declare a write binding.",
                DateTimeOffset.UtcNow));
        }

        var valueErrors = ValueSchemaValidator.ValidateValue(request.Value, property.Value, "property.value");
        if (valueErrors.Count > 0)
        {
            return Complete(actionRequest, instance, Failure(
                actionRequest.RequestId,
                InvocationErrorCode.InvalidArgument,
                string.Join("; ", valueErrors),
                DateTimeOffset.UtcNow));
        }

        var action = instance.Package.Contract.GetAction(binding.ActionId);
        var valuePath = binding.ValuePath ?? InferSingleInputPath(action);
        if (valuePath is null)
        {
            return Complete(actionRequest, instance, Failure(
                actionRequest.RequestId,
                InvocationErrorCode.InvalidArgument,
                $"Property '{property.Id}' requires an explicit write ValuePath.",
                DateTimeOffset.UtcNow));
        }

        actionRequest = actionRequest with
        {
            Arguments = MergeWriteArguments(binding.FixedArguments, valuePath, request.Value)
        };
        return await InvokeAsync(actionRequest, endpoint, cancellationToken);
    }

    private static string? InferSingleInputPath(ActionDescriptor action) =>
        action.Input.Properties is { Count: 1 } properties
            ? properties.Keys.First()
            : null;

    private static JsonElement MergeWriteArguments(
        JsonElement? fixedArguments,
        string valuePath,
        JsonElement value)
    {
        var arguments = new Dictionary<string, JsonElement?>(StringComparer.Ordinal);
        if (fixedArguments is { ValueKind: JsonValueKind.Object } fixedObject)
        {
            foreach (var property in fixedObject.EnumerateObject())
            {
                arguments[property.Name] = property.Value;
            }
        }

        arguments[valuePath] = value;
        return JsonSerializer.SerializeToElement(arguments, PluginJson.Options);
    }

    private static bool TryGetValuePath(JsonElement? output, string path, out JsonElement? value)
    {
        value = output;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (value is null || value.Value.ValueKind != JsonValueKind.Object ||
                !value.Value.TryGetProperty(segment, out var next))
            {
                return false;
            }

            value = next;
        }

        return true;
    }

    private InvocationResult Complete(
        InvokeRequest request,
        DeviceInstance instance,
        InvocationResult? result,
        ActionDescriptor? action = null)
    {
        var normalized = Normalize(request, result, action);
        _auditor.Record(ControlOperationAuditEntryFactory.Create(request, instance, normalized));
        return normalized;
    }

    private static InvocationResult Normalize(
        InvokeRequest request,
        InvocationResult? result,
        ActionDescriptor? action)
    {
        if (result is null)
        {
            return InvalidOutput(request, "The endpoint returned no result.", null);
        }

        if (!string.Equals(result.RequestId, request.RequestId, StringComparison.Ordinal))
        {
            return InvalidOutput(request,
                $"The endpoint returned RequestId '{result.RequestId}' instead of '{request.RequestId}'.",
                result);
        }

        if (result.CompletedAtUtc < result.StartedAtUtc)
        {
            return InvalidOutput(request, "The endpoint returned CompletedAtUtc before StartedAtUtc.", result);
        }

        if (!Enum.IsDefined(result.Status) || !Enum.IsDefined(result.Completion))
        {
            return InvalidOutput(request, "The endpoint returned an unknown status or completion value.", result);
        }

        if (result.Status == InvocationStatus.Succeeded)
        {
            if (result.Completion != CompletionCertainty.Certain || result.Error is not null)
            {
                return InvalidOutput(request, "A successful result must be certain and contain no error.", result);
            }

            if (action is null)
            {
                return InvalidOutput(request, "The successful result has no action descriptor for output validation.", result);
            }

            var outputErrors = ValueSchemaValidator.ValidateValue(result.Output, action.Output, "output");
            return outputErrors.Count > 0
                ? InvalidOutput(request, string.Join("; ", outputErrors), result)
                : result;
        }

        return result.Error is null
            ? InvalidOutput(request, $"The non-success status '{result.Status}' requires an error.", result)
            : result;
    }

    private static InvocationResult InvalidOutput(
        InvokeRequest request,
        string message,
        InvocationResult? original) =>
        InvocationResult.Failed(
            request.RequestId,
            new InvocationError(InvocationErrorCode.InvalidOutput, message),
            original?.StartedAtUtc ?? DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

    private InvocationResult Failure(
        string requestId,
        InvocationErrorCode code,
        string message,
        DateTimeOffset startedAtUtc) =>
        InvocationResult.Failed(
            requestId,
            new InvocationError(code, message),
            startedAtUtc,
            DateTimeOffset.UtcNow);

    private static TimeSpan? Remaining(
        InvokeRequest request,
        ActionDescriptor action,
        DateTimeOffset startedAtUtc,
        DateTimeOffset nowUtc)
    {
        if (request.DeadlineUtc is { } deadline)
        {
            return deadline - nowUtc;
        }

        return action.SuggestedTimeoutMs is { } timeoutMs
            ? startedAtUtc.AddMilliseconds(timeoutMs) - nowUtc
            : null;
    }

    private static string CreateOwnerId(InvokeRequest request)
    {
        if (request.Context.RunId is { } runId)
        {
            return $"run:{runId:N}";
        }

        if (!string.IsNullOrWhiteSpace(request.Context.NodeId))
        {
            return $"{request.Context.Caller}:{request.Context.NodeId}";
        }

        if (!string.IsNullOrWhiteSpace(request.Context.Actor))
        {
            return $"{request.Context.Caller}:{request.Context.Actor}";
        }

        return $"{request.Context.Caller}:{request.RequestId}";
    }
}
