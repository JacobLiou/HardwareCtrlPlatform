using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public enum ConformanceCheckStatus
{
    Passed,
    Failed,
    Skipped
}

public sealed record ConformanceCheckResult(
    string Name,
    ConformanceCheckStatus Status,
    string Details);

public sealed record ConformanceReport(
    string DriverId,
    string DriverVersion,
    IReadOnlyList<ConformanceCheckResult> Checks)
{
    public bool Succeeded => Checks.All(check => check.Status != ConformanceCheckStatus.Failed);
}

public sealed class DriverConformanceRunner(GenericInvoker invoker)
{
    private readonly GenericInvoker _invoker = invoker ?? throw new ArgumentNullException(nameof(invoker));

    public async Task<ConformanceReport> RunAsync(
        DeviceInstance instance,
        IDriverEndpoint endpoint,
        IConformanceEndpointController? controller = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(endpoint);
        var checks = new List<ConformanceCheckResult>();
        var action = instance.Package.Contract.Capabilities.Actions
            .FirstOrDefault(candidate => candidate.SideEffect == ActionSideEffect.ReadOnly);

        checks.Add(await RunCheck("discovery", () =>
        {
            if (action is null)
            {
                throw new InvalidOperationException("No read-only Action is available for safe conformance invocation.");
            }

            var count = instance.Package.Contract.Capabilities.Actions.Count;
            return Task.FromResult($"Discovered {count} Action(s); safe probe: {action.Id}.");
        }));

        checks.Add(await RunCheck("connect", async () =>
        {
            var result = await endpoint.ConnectAsync(instance, cancellationToken);
            return result.Success
                ? $"Connected: {result.State}."
                : throw new InvalidOperationException(result.Message ?? "Connect failed.");
        }));

        checks.Add(await RunCheck("health", async () =>
        {
            var result = await endpoint.GetHealthAsync(instance, cancellationToken);
            return result.IsHealthy
                ? $"Healthy: {result.State}."
                : throw new InvalidOperationException(result.Message ?? "Health check failed.");
        }));

        if (action is not null)
        {
            checks.Add(await RunCheck("action", async () =>
            {
                var result = await Invoke(instance, endpoint, action, cancellationToken: cancellationToken);
                return result.Status == InvocationStatus.Succeeded
                    ? $"Action {action.Id} succeeded."
                    : throw new InvalidOperationException(result.Error?.Message ?? "Action failed.");
            }));

            checks.Add(await RunCheck("invalid-arguments", async () =>
            {
                if (action.Input.Properties is null || action.Input.Properties.Count == 0)
                {
                    return ConformanceCheckStatus.Skipped.ToString();
                }

                var result = await Invoke(
                    instance,
                    endpoint,
                    action,
                    Parse("{\"__conformance_invalid\":true}"),
                    cancellationToken: cancellationToken);
                return result.Status == InvocationStatus.Failed &&
                    result.Error?.Code == InvocationErrorCode.InvalidArgument
                    ? "Invalid arguments were rejected before endpoint invocation."
                    : throw new InvalidOperationException("Invalid arguments were not rejected correctly.");
            }));

            checks.Add(await RunCheck("invalid-output", async () =>
            {
                if (controller is null)
                {
                    return ConformanceCheckStatus.Skipped.ToString();
                }

                controller.ReturnInvalidOutputOnce();
                var result = await Invoke(instance, endpoint, action, cancellationToken: cancellationToken);
                return result.Status == InvocationStatus.Failed &&
                    result.Error?.Code == InvocationErrorCode.InvalidOutput
                    ? "Invalid output was rejected and audited."
                    : throw new InvalidOperationException("Invalid output was not rejected correctly.");
            }));

            checks.Add(await RunCheck("timeout", async () =>
            {
                if (controller is null)
                {
                    return ConformanceCheckStatus.Skipped.ToString();
                }

                controller.DelayNextInvocation(TimeSpan.FromMilliseconds(200));
                var result = await Invoke(
                    instance,
                    endpoint,
                    action,
                    deadlineUtc: DateTimeOffset.UtcNow.AddMilliseconds(100),
                    cancellationToken: cancellationToken);
                return result.Status == InvocationStatus.TimedOut &&
                    result.Completion == CompletionCertainty.Unknown
                    ? "Timeout returned with unknown device completion."
                    : throw new InvalidOperationException("Timeout semantics were not enforced.");
            }));

            checks.Add(await RunCheck("cancellation", async () =>
            {
                if (controller is null || !action.SupportsCancellation)
                {
                    return ConformanceCheckStatus.Skipped.ToString();
                }

                controller.ConfirmCancellationOnNextInvocation();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromMilliseconds(30));
                var result = await Invoke(instance, endpoint, action, cancellationToken: cts.Token);
                return result.Status == InvocationStatus.Cancelled
                    ? "Driver confirmed cancellation."
                    : throw new InvalidOperationException("Driver cancellation was not confirmed.");
            }));
        }

        checks.Add(await RunCheck("events", async () =>
        {
            var descriptor = instance.Package.Contract.Capabilities.Events.FirstOrDefault();
            if (descriptor is null)
            {
                return ConformanceCheckStatus.Skipped.ToString();
            }

            DriverEventEnvelope? received = null;
            await foreach (var envelope in endpoint.SubscribeAsync(
                instance,
                [descriptor.Id],
                cancellationToken))
            {
                received = envelope;
                break;
            }

            if (received is null)
            {
                throw new InvalidOperationException("No event was received.");
            }

            var errors = ValueSchemaValidator.ValidateValue(received.Payload, descriptor.Payload, "event.payload");
            return errors.Count == 0
                ? $"Event {descriptor.Id} matched its payload schema."
                : throw new InvalidOperationException(string.Join("; ", errors));
        }));

        checks.Add(await RunCheck("disconnect", async () =>
        {
            var result = await endpoint.DisconnectAsync(instance, cancellationToken);
            return result.Success
                ? $"Disconnected: {result.State}."
                : throw new InvalidOperationException(result.Message ?? "Disconnect failed.");
        }));

        return new ConformanceReport(
            instance.Definition.DriverId,
            instance.Definition.DriverVersion,
            checks);
    }

    private async Task<InvocationResult> Invoke(
        DeviceInstance instance,
        IDriverEndpoint endpoint,
        ActionDescriptor action,
        JsonElement? arguments = null,
        DateTimeOffset? deadlineUtc = null,
        CancellationToken cancellationToken = default)
    {
        var request = new InvokeRequest(
            Guid.NewGuid().ToString("N"),
            instance.Definition.InstanceId,
            action.Id,
            arguments ?? ConformanceValueFactory.Create(action.Input),
            new InvocationContext(
                InvocationCallerKind.Debug,
                instance.Definition.EffectiveResourceKey,
                NodeId: "conformance"),
            deadlineUtc);
        return await _invoker.InvokeAsync(request, endpoint, cancellationToken);
    }

    private static async Task<ConformanceCheckResult> RunCheck(
        string name,
        Func<Task<string>> check)
    {
        try
        {
            var details = await check();
            if (details == ConformanceCheckStatus.Skipped.ToString())
            {
                return new ConformanceCheckResult(name, ConformanceCheckStatus.Skipped, "Not applicable.");
            }

            return new ConformanceCheckResult(name, ConformanceCheckStatus.Passed, details);
        }
        catch (Exception ex)
        {
            return new ConformanceCheckResult(name, ConformanceCheckStatus.Failed, ex.Message);
        }
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}

public static class ConformanceValueFactory
{
    public static JsonElement Create(ValueSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (schema.EnumValues is { Count: > 0 })
        {
            return schema.EnumValues[0].Clone();
        }

        return schema.Type switch
        {
            SchemaType.Null => JsonSerializer.SerializeToElement<object?>(null),
            SchemaType.Boolean => JsonSerializer.SerializeToElement(true),
            SchemaType.Integer => JsonSerializer.SerializeToElement(IntegerMinimum(schema)),
            SchemaType.Number => JsonSerializer.SerializeToElement(NumberMinimum(schema)),
            SchemaType.String => JsonSerializer.SerializeToElement(StringValue(schema)),
            SchemaType.Object => ObjectValue(schema),
            SchemaType.Array => ArrayValue(schema),
            _ => throw new NotSupportedException($"Unsupported schema type {schema.Type}.")
        };
    }

    private static long IntegerMinimum(ValueSchema schema)
    {
        var minimum = schema.Minimum is { } value ? (long)Math.Ceiling(value) : 1;
        return schema.ExclusiveMinimum ? minimum + 1 : minimum;
    }

    private static double NumberMinimum(ValueSchema schema)
    {
        var minimum = schema.Minimum ?? 1;
        return schema.ExclusiveMinimum ? minimum + 1 : minimum;
    }

    private static string StringValue(ValueSchema schema)
    {
        var length = Math.Max(schema.MinLength ?? 1, 1);
        return new string('x', length);
    }

    private static JsonElement ObjectValue(ValueSchema schema)
    {
        var value = new Dictionary<string, object?>();
        if (schema.Properties is not null && schema.Required is not null)
        {
            foreach (var name in schema.Required)
            {
                value[name] = Create(schema.Properties[name]);
            }
        }

        return JsonSerializer.SerializeToElement(value);
    }

    private static JsonElement ArrayValue(ValueSchema schema)
    {
        if (schema.Items is null)
        {
            throw new InvalidOperationException("Array schema has no item schema.");
        }

        var count = Math.Max(schema.MinItems ?? 0, 0);
        var values = Enumerable.Range(0, count)
            .Select(_ => Create(schema.Items))
            .ToArray();
        return JsonSerializer.SerializeToElement(values);
    }
}
