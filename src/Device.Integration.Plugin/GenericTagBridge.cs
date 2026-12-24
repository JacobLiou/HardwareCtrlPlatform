using System.Text.Json;
using System.Threading.Channels;
using Device.Contracts.Common;
using Device.Contracts.Tags;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Device.Integration.Plugin;

public sealed class GenericTagBridge : ITagWriter
{
    private readonly PluginTagBridgeOptions _options;
    private readonly ITagStore? _store;
    private readonly object _lifecycleGate = new();
    private DeviceInstance? _instance;
    private GenericInvoker? _invoker;
    private IDriverEndpoint? _endpoint;
    private CancellationTokenSource? _stopping;
    private List<Task> _tasks = [];

    public GenericTagBridge(PluginTagBridgeOptions options, ITagStore? store)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store;
    }

    public IReadOnlyCollection<string> PropertyTagIds => _options.Tags
        .Select(tag => tag.TagId)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public bool IsRunning { get; private set; }

    public void Attach(DeviceInstance instance, GenericInvoker invoker, IDriverEndpoint endpoint)
    {
        ValidateDefinitions(instance);
        _instance = instance;
        _invoker = invoker;
        _endpoint = endpoint;
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null || IsRunning)
        {
            return Task.CompletedTask;
        }

        if (_instance is null || _invoker is null || _endpoint is null)
        {
            throw new InvalidOperationException("GenericTagBridge must be attached before StartAsync.");
        }

        _stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        foreach (var tag in _options.Tags.Where(tag => tag.Access != TagAccess.Write))
        {
            _store.Publish(new TagSnapshot(
                tag.TagId,
                null,
                tag.Unit,
                TagQuality.Unknown,
                DateTimeOffset.UtcNow,
                "Waiting for first plugin property read."));
        }

        foreach (var eventTag in _options.Events)
        {
            _store.Publish(new TagSnapshot(
                eventTag.TagId,
                null,
                eventTag.Unit,
                TagQuality.Unknown,
                DateTimeOffset.UtcNow,
                "Waiting for first plugin event."));
        }

        _tasks = [];
        foreach (var eventTag in _options.Events)
        {
            _tasks.Add(EventPumpAsync(eventTag, _stopping.Token));
        }

        if (_options.Tags.Any(tag => tag.Access != TagAccess.Write))
        {
            _tasks.Add(PollPropertiesAsync(_stopping.Token));
        }

        IsRunning = true;
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        var stopping = _stopping;
        if (stopping is null)
        {
            return;
        }

        stopping.Cancel();
        try
        {
            await Task.WhenAll(_tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _tasks = [];
        stopping.Dispose();
        _stopping = null;
        IsRunning = false;
    }

    public async Task<DeviceResult> WriteAsync(string tagId, object? value, CancellationToken cancellationToken)
    {
        var definition = _options.Tags.FirstOrDefault(tag =>
            string.Equals(tag.TagId, tagId, StringComparison.OrdinalIgnoreCase));
        if (definition is null)
        {
            return DeviceResult.Fail(DeviceErrorCode.NotFound, $"Plugin tag '{tagId}' is not registered.", tagId);
        }

        if (definition.Access == TagAccess.Read)
        {
            return DeviceResult.Fail(DeviceErrorCode.NotSupported, $"Plugin tag '{tagId}' is read-only.", tagId);
        }

        if (_instance is null || _invoker is null || _endpoint is null)
        {
            return DeviceResult.Fail(DeviceErrorCode.Offline, "Plugin tag bridge is not attached.", tagId);
        }

        var requestId = Guid.NewGuid().ToString("N");
        var request = new PropertyWriteRequest(
            requestId,
            _instance.Definition.InstanceId,
            definition.PropertyId,
            ToJsonElement(value),
            new InvocationContext(
                InvocationCallerKind.Debug,
                _instance.Definition.EffectiveResourceKey,
                NodeId: "tag-bridge",
                Actor: "tag-bridge"),
            Deadline(definition.TimeoutMs));
        var result = await _invoker.WritePropertyAsync(request, _endpoint, cancellationToken);
        if (result.Status == InvocationStatus.Succeeded)
        {
            return DeviceResult.Ok(_instance.Definition.InstanceId, requestId);
        }

        return DeviceResult.Fail(
            ToDeviceError(result.Error?.Code),
            SanitizeMessage(_instance, result.Error?.Message ?? result.DriverDiagnostic ?? result.Status.ToString()),
            _instance.Definition.InstanceId,
            requestId);
    }

    private async Task PollPropertiesAsync(CancellationToken cancellationToken)
    {
        var states = _options.Tags.ToDictionary(
            tag => tag.TagId,
            _ => new PollState(),
            StringComparer.OrdinalIgnoreCase);
        var nextDue = _options.Tags.ToDictionary(
            tag => tag.TagId,
            _ => DateTimeOffset.UtcNow,
            StringComparer.OrdinalIgnoreCase);

        while (!cancellationToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var tag in _options.Tags.Where(tag => tag.Access != TagAccess.Write))
            {
                if (now >= nextDue[tag.TagId])
                {
                    await ReadAndPublishAsync(tag, states[tag.TagId], cancellationToken).ConfigureAwait(false);
                    nextDue[tag.TagId] = DateTimeOffset.UtcNow.AddMilliseconds(Period(tag));
                }

                ApplyStale(tag, states[tag.TagId]);
            }

            var delay = nextDue.Values.Min() - DateTimeOffset.UtcNow;
            if (delay < TimeSpan.FromMilliseconds(1))
            {
                delay = TimeSpan.FromMilliseconds(1);
            }

            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ReadAndPublishAsync(
        PluginTagDefinition tag,
        PollState state,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _invoker!.ReadPropertyAsync(
                new PropertyReadRequest(
                    Guid.NewGuid().ToString("N"),
                    _instance!.Definition.InstanceId,
                    tag.PropertyId,
                    new InvocationContext(
                        InvocationCallerKind.Debug,
                        _instance.Definition.EffectiveResourceKey,
                        NodeId: "tag-bridge",
                        Actor: "tag-bridge"),
                    Deadline(tag.TimeoutMs)),
                _endpoint!,
                cancellationToken).ConfigureAwait(false);

            if (result.Status == InvocationStatus.Succeeded)
            {
                state.LastGoodUtc = DateTimeOffset.UtcNow;
                state.LastQuality = TagQuality.Good;
                _store!.Publish(new TagSnapshot(
                    tag.TagId,
                    ToObject(result.Output, tag.ValuePath),
                    tag.Unit ?? Property(tag).Value.Unit,
                    TagQuality.Good,
                    state.LastGoodUtc.Value));
                return;
            }

            var quality = result.Status switch
            {
                InvocationStatus.TimedOut => TagQuality.Stale,
                InvocationStatus.Indeterminate => TagQuality.Unknown,
                _ => TagQuality.Bad
            };
            state.LastQuality = quality;
            _store!.Publish(new TagSnapshot(
                tag.TagId,
                null,
                tag.Unit ?? Property(tag).Value.Unit,
                quality,
                DateTimeOffset.UtcNow,
                SanitizeMessage(_instance, result.Error?.Message ?? result.DriverDiagnostic ?? result.Status.ToString())));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            state.LastQuality = TagQuality.Bad;
            _store!.Publish(new TagSnapshot(
                tag.TagId,
                null,
                tag.Unit,
                TagQuality.Bad,
                DateTimeOffset.UtcNow,
                SanitizeMessage(_instance!, ex.Message)));
        }
    }

    private void ApplyStale(PluginTagDefinition tag, PollState state)
    {
        if (state.LastGoodUtc is null || state.LastQuality is not (TagQuality.Good or TagQuality.Bad))
        {
            return;
        }

        var threshold = TimeSpan.FromMilliseconds(StaleAfter(tag));
        if (DateTimeOffset.UtcNow - state.LastGoodUtc.Value <= threshold)
        {
            return;
        }

        state.LastQuality = TagQuality.Stale;
        _store!.Publish(new TagSnapshot(
            tag.TagId,
            null,
            tag.Unit ?? Property(tag).Value.Unit,
            TagQuality.Stale,
            DateTimeOffset.UtcNow,
            $"No successful plugin update within {StaleAfter(tag)} ms."));
    }

    private async Task EventPumpAsync(PluginEventTagDefinition tag, CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<DriverEventEnvelope>(new BoundedChannelOptions(100)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
        var producer = ProduceEventsAsync(tag, channel.Writer, cancellationToken);
        var consumer = ConsumeEventsAsync(tag, channel.Reader, cancellationToken);
        await Task.WhenAll(producer, consumer).ConfigureAwait(false);
    }

    private async Task ProduceEventsAsync(
        PluginEventTagDefinition tag,
        ChannelWriter<DriverEventEnvelope> writer,
        CancellationToken cancellationToken)
    {
        var dropped = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await foreach (var envelope in _endpoint!.SubscribeAsync(
                        _instance!,
                        [tag.EventId],
                        cancellationToken))
                    {
                        if (!writer.TryWrite(envelope))
                        {
                            dropped++;
                            _store!.Publish(new TagSnapshot(
                                tag.TagId,
                                null,
                                tag.Unit,
                                TagQuality.Stale,
                                DateTimeOffset.UtcNow,
                                $"Plugin event queue overflow; dropped {dropped} event(s)."));
                        }
                    }

                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex) when (IsGracefulSubscriptionClose(ex))
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _store!.Publish(new TagSnapshot(
                        tag.TagId,
                        null,
                        tag.Unit,
                        TagQuality.Bad,
                        DateTimeOffset.UtcNow,
                        SanitizeMessage(_instance!, ex.Message)));
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task ConsumeEventsAsync(
        PluginEventTagDefinition tag,
        ChannelReader<DriverEventEnvelope> reader,
        CancellationToken cancellationToken)
    {
        var descriptor = _instance!.Package.Contract.GetEvent(tag.EventId);
        await foreach (var envelope in reader.ReadAllAsync(cancellationToken))
        {
            var errors = ValueSchemaValidator.ValidateValue(envelope.Payload, descriptor.Payload, "event.payload");
            if (errors.Count > 0)
            {
                _store!.Publish(new TagSnapshot(
                    tag.TagId,
                    null,
                    tag.Unit,
                    TagQuality.Bad,
                    DateTimeOffset.UtcNow,
                    SanitizeMessage(_instance, string.Join("; ", errors))));
                continue;
            }

            if (!TryGetValuePath(envelope.Payload, tag.ValuePath, out var value))
            {
                _store!.Publish(new TagSnapshot(
                    tag.TagId,
                    null,
                    tag.Unit,
                    TagQuality.Bad,
                    DateTimeOffset.UtcNow,
                    $"Event value path '{tag.ValuePath}' was not present."));
                continue;
            }

            _store!.Publish(new TagSnapshot(
                tag.TagId,
                ToObject(value),
                tag.Unit,
                TagQuality.Good,
                envelope.OccurredAtUtc == default ? DateTimeOffset.UtcNow : envelope.OccurredAtUtc));
        }
    }

    private void ValidateDefinitions(DeviceInstance instance)
    {
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in _options.Tags)
        {
            if (string.IsNullOrWhiteSpace(tag.TagId) || string.IsNullOrWhiteSpace(tag.PropertyId))
            {
                errors.Add("Plugin tag TagId and PropertyId are required.");
                continue;
            }

            if (!ids.Add(tag.TagId))
            {
                errors.Add($"Duplicate plugin TagId '{tag.TagId}'.");
            }

            var property = instance.Package.Contract.GetProperty(tag.PropertyId);
            if (tag.Access != TagAccess.Write && property.Read is null)
            {
                errors.Add($"Plugin tag '{tag.TagId}' requires read binding '{tag.PropertyId}'.");
            }

            if (tag.Access != TagAccess.Read && property.Write is null)
            {
                errors.Add($"Plugin tag '{tag.TagId}' requires write binding '{tag.PropertyId}'.");
            }

            if (Period(tag) <= 0 || StaleAfter(tag) <= 0 || tag.TimeoutMs <= 0)
            {
                errors.Add($"Plugin tag '{tag.TagId}' periods and timeout must be positive.");
            }
        }

        foreach (var eventTag in _options.Events)
        {
            if (string.IsNullOrWhiteSpace(eventTag.TagId) || string.IsNullOrWhiteSpace(eventTag.EventId))
            {
                errors.Add("Plugin event TagId and EventId are required.");
                continue;
            }

            if (!ids.Add(eventTag.TagId))
            {
                errors.Add($"Duplicate plugin TagId '{eventTag.TagId}'.");
            }

            _ = instance.Package.Contract.GetEvent(eventTag.EventId);
        }

        if (errors.Count > 0)
        {
            throw new ContractValidationException(errors);
        }
    }

    private PropertyDescriptor Property(PluginTagDefinition tag) =>
        _instance!.Package.Contract.GetProperty(tag.PropertyId);

    private int Period(PluginTagDefinition tag) =>
        tag.PeriodMs ?? _instance!.Package.Contract.GetProperty(tag.PropertyId).RecommendedPollMs ?? 500;

    private int StaleAfter(PluginTagDefinition tag) =>
        tag.StaleAfterMs ?? Math.Max(Period(tag) * 3, 1000);

    private static DateTimeOffset? Deadline(int? timeoutMs) =>
        timeoutMs is > 0 ? DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs.Value) : null;

    private static JsonElement ToJsonElement(object? value) =>
        value is JsonElement element ? element : JsonSerializer.SerializeToElement(value, PluginJson.Options);

    private static object? ToObject(JsonElement? value, string? valuePath = null)
    {
        if (value is null || !TryGetValuePath(value, valuePath, out var extracted))
        {
            return null;
        }

        var actual = extracted!.Value;
        return actual.ValueKind switch
        {
            JsonValueKind.String => actual.GetString(),
            JsonValueKind.Number => actual.GetDouble(),
            JsonValueKind.True or JsonValueKind.False => actual.GetBoolean(),
            JsonValueKind.Null => null,
            _ => actual.Clone()
        };
    }

    private static bool TryGetValuePath(JsonElement? value, string? path, out JsonElement? output)
    {
        output = value;
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (output is null || output.Value.ValueKind != JsonValueKind.Object ||
                !output.Value.TryGetProperty(segment, out var next))
            {
                return false;
            }

            output = next;
        }

        return true;
    }

    private static bool IsGracefulSubscriptionClose(Exception ex) =>
        ex is EndOfStreamException ||
        ex.Message.Contains("transport closed before a complete frame", StringComparison.OrdinalIgnoreCase) ||
        ex.Message.Contains("pipe is being closed", StringComparison.OrdinalIgnoreCase);

    private static DeviceErrorCode ToDeviceError(InvocationErrorCode? code) => code switch
    {
        InvocationErrorCode.Offline => DeviceErrorCode.Offline,
        InvocationErrorCode.InvalidArgument => DeviceErrorCode.InvalidArgument,
        InvocationErrorCode.Busy => DeviceErrorCode.Busy,
        InvocationErrorCode.Timeout => DeviceErrorCode.Timeout,
        InvocationErrorCode.Cancelled => DeviceErrorCode.Cancelled,
        InvocationErrorCode.NotSupported => DeviceErrorCode.NotSupported,
        InvocationErrorCode.DriverError or InvocationErrorCode.InvalidOutput => DeviceErrorCode.DriverError,
        InvocationErrorCode.CommunicationError or InvocationErrorCode.HostUnavailable => DeviceErrorCode.CommunicationError,
        InvocationErrorCode.NotFound => DeviceErrorCode.NotFound,
        _ => DeviceErrorCode.UnexpectedError
    };

    public static string SanitizeMessage(DeviceInstance instance, string? message)
    {
        var sanitized = message ?? string.Empty;
        foreach (var secret in instance.Definition.SecretReferences?.Values ?? Enumerable.Empty<string>())
        {
            if (!string.IsNullOrWhiteSpace(secret))
            {
                sanitized = sanitized.Replace(secret, "***", StringComparison.OrdinalIgnoreCase);
            }
        }

        foreach (var parameter in instance.Package.Contract.Capabilities.Connection.Parameters.Where(parameter => parameter.Secret))
        {
            if (instance.Definition.ConnectionValues?.TryGetValue(parameter.Name, out var value) == true &&
                value is not null)
            {
                sanitized = sanitized.Replace(value.Value.ToString(), "***", StringComparison.OrdinalIgnoreCase);
            }
        }

        return sanitized;
    }

    private sealed class PollState
    {
        public DateTimeOffset? LastGoodUtc { get; set; }
        public TagQuality LastQuality { get; set; } = TagQuality.Unknown;
    }
}
