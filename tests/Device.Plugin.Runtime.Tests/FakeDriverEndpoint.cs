using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime.Tests;

internal enum FakeInvocationBehavior
{
    Normal,
    InvalidOutput,
    Delay,
    ConfirmCancellation,
    MismatchedRequestId
}

internal sealed class FakeDriverEndpoint : IDriverEndpoint, IConformanceEndpointController
{
    private readonly Queue<DriverEventEnvelope> _events = new();
    private FakeInvocationBehavior _nextBehavior;
    private TimeSpan _delay;
    private DeviceInstanceState _state = DeviceInstanceState.Offline;

    public int InvocationCount { get; private set; }
    public InvokeRequest? LastRequest { get; private set; }
    public Func<InvokeRequest, JsonElement?>? OutputFactory { get; set; }

    public void ReturnInvalidOutputOnce() => _nextBehavior = FakeInvocationBehavior.InvalidOutput;

    public void DelayNextInvocation(TimeSpan delay)
    {
        _delay = delay;
        _nextBehavior = FakeInvocationBehavior.Delay;
    }

    public void ConfirmCancellationOnNextInvocation() =>
        _nextBehavior = FakeInvocationBehavior.ConfirmCancellation;

    public void ReturnMismatchedRequestIdOnce() =>
        _nextBehavior = FakeInvocationBehavior.MismatchedRequestId;

    public void QueueEvent(DriverEventEnvelope envelope) => _events.Enqueue(envelope);

    public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken)
    {
        _state = DeviceInstanceState.Online;
        return Task.FromResult(DriverLifecycleResult.Connected("fake connected"));
    }

    public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken)
    {
        _state = DeviceInstanceState.Offline;
        return Task.FromResult(DriverLifecycleResult.Disconnected("fake disconnected"));
    }

    public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
        Task.FromResult(new DriverHealthSnapshot(
            _state,
            _state == DeviceInstanceState.Online,
            "fake health",
            DateTimeOffset.UtcNow));

    public async Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        DeviceInstance instance,
        CancellationToken cancellationToken)
    {
        InvocationCount++;
        LastRequest = request;
        var behavior = _nextBehavior;
        _nextBehavior = FakeInvocationBehavior.Normal;
        var started = DateTimeOffset.UtcNow;

        if (behavior == FakeInvocationBehavior.ConfirmCancellation)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return InvocationResult.Cancelled(request.RequestId, started, DateTimeOffset.UtcNow);
            }
        }

        if (behavior == FakeInvocationBehavior.Delay)
        {
            await Task.Delay(_delay, CancellationToken.None);
        }

        var requestId = behavior == FakeInvocationBehavior.MismatchedRequestId
            ? "MISMATCHED"
            : request.RequestId;
        var output = behavior == FakeInvocationBehavior.InvalidOutput
            ? Parse("{\"unexpected\":true}")
            : CreateOutput(request);
        return InvocationResult.Succeeded(requestId, output, started, DateTimeOffset.UtcNow);
    }

    public Task<InvocationResult> CancelAsync(
        CancelInvocationRequest request,
        DeviceInstance instance,
        CancellationToken cancellationToken) =>
        Task.FromResult(InvocationResult.Cancelled(
            request.RequestId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow));

    public async IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(
        DeviceInstance instance,
        IReadOnlyCollection<string> eventIds,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        while (_events.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var envelope = _events.Dequeue();
            if (eventIds.Contains(envelope.EventId, StringComparer.OrdinalIgnoreCase))
            {
                yield return envelope;
            }
        }
    }

    private JsonElement? CreateOutput(InvokeRequest request)
    {
        if (OutputFactory is not null)
        {
            return OutputFactory(request);
        }

        return request.ActionId switch
        {
            "power.read" => Parse("{\"value\":-10,\"unit\":\"dBm\",\"wavelengthNm\":1550}"),
            "path.switch" => Parse("{\"inputPort\":1,\"outputPort\":2}"),
            _ => Parse("{}")
        };
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
