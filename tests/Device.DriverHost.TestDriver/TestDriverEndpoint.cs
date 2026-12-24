using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Device.DriverHost.TestDriver;

public sealed class TestDriverEndpoint : IDriverEndpoint
{
    private readonly int _delayMs = ReadDelay();
    private DeviceInstanceState _state = DeviceInstanceState.Offline;

    public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken)
    {
        _state = DeviceInstanceState.Online;
        return Task.FromResult(DriverLifecycleResult.Connected("test driver connected"));
    }

    public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken)
    {
        _state = DeviceInstanceState.Offline;
        return Task.FromResult(DriverLifecycleResult.Disconnected("test driver disconnected"));
    }

    public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
        Task.FromResult(new DriverHealthSnapshot(
            _state,
            _state == DeviceInstanceState.Online,
            "test driver health",
            DateTimeOffset.UtcNow));

    public async Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        DeviceInstance instance,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        Console.WriteLine($"INVOKE_START {request.ActionId}");
        if (_delayMs > 0)
        {
            await Task.Delay(_delayMs, CancellationToken.None);
        }

        if (request.ActionId != "power.read")
        {
            return InvocationResult.Failed(
                request.RequestId,
                new InvocationError(InvocationErrorCode.NotSupported, $"Unsupported action {request.ActionId}."),
                started,
                DateTimeOffset.UtcNow);
        }

        return InvocationResult.Succeeded(
            request.RequestId,
            Parse("{\"value\":-10,\"unit\":\"dBm\",\"wavelengthNm\":1550}"),
            started,
            DateTimeOffset.UtcNow);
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
        if (eventIds.Contains("health.changed", StringComparer.OrdinalIgnoreCase))
        {
            yield return new DriverEventEnvelope(
                instance.Definition.InstanceId,
                "health.changed",
                Parse("{\"state\":\"online\"}"),
                DateTimeOffset.UtcNow);
        }
    }

    private static int ReadDelay() =>
        int.TryParse(Environment.GetEnvironmentVariable("TEST_DRIVER_DELAY_MS"), out var delay)
            ? delay
            : 0;

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
