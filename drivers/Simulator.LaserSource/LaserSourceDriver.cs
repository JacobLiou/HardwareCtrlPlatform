using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;

namespace Simulator.LaserSource.Driver;

public sealed class LaserSourceDriver : IDriverImplementation
{
    private readonly object _gate = new();
    private readonly int _fixedDelayMs = ReadInt("SIMULATOR_FIXED_DELAY_MS");
    private readonly bool _forceOffline = ReadBool("SIMULATOR_FORCE_OFFLINE");
    private int _failNextCount = ReadInt("SIMULATOR_FAIL_NEXT_COUNT");
    private double _wavelengthNm = 1550;
    private bool _outputEnabled;
    private SdkDeviceState _state = SdkDeviceState.Online;

    public Task<SdkDriverLifecycleResult> ConnectAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        lock (_gate) { _state = SdkDeviceState.Online; }
        return Task.FromResult(SdkDriverLifecycleResult.Connected("laser connected"));
    }

    public Task<SdkDriverLifecycleResult> DisconnectAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        lock (_gate) { _state = SdkDeviceState.Offline; }
        return Task.FromResult(SdkDriverLifecycleResult.Disconnected("laser disconnected"));
    }

    public Task<SdkDriverHealthSnapshot> GetHealthAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        var state = EffectiveState();
        return Task.FromResult(new SdkDriverHealthSnapshot(state, state == SdkDeviceState.Online, $"laser {state}", DateTimeOffset.UtcNow));
    }

    public async Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        SdkDriverInstance instance,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        var early = await BeforeOperation(request.RequestId, started, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        try
        {
            return request.ActionId switch
            {
                "state.read" => ReadState(request.RequestId, started),
                "wavelength.set" => SetWavelength(request, started),
                "output.set" => SetOutput(request, started),
                _ => Failure(request.RequestId, InvocationErrorCode.NotSupported, $"Unsupported action {request.ActionId}.", started)
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        {
            return Failure(request.RequestId, InvocationErrorCode.InvalidArgument, ex.Message, started);
        }
    }

    public Task<InvocationResult> CancelAsync(
        CancelInvocationRequest request,
        SdkDriverInstance instance,
        CancellationToken cancellationToken) =>
        Task.FromResult(InvocationResult.Cancelled(request.RequestId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

    public async IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(
        SdkDriverInstance instance,
        IReadOnlyCollection<string> eventIds,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (eventIds.Contains("health.changed", StringComparer.OrdinalIgnoreCase))
        {
            var state = EffectiveState().ToString().ToLowerInvariant();
            yield return new DriverEventEnvelope(
                instance.InstanceId,
                "health.changed",
                JsonSerializer.SerializeToElement(new { state }, PluginJson.Options),
                DateTimeOffset.UtcNow);
        }
    }

    private InvocationResult ReadState(string requestId, DateTimeOffset started)
    {
        lock (_gate)
        {
            return InvocationResult.Succeeded(
                requestId,
                JsonSerializer.SerializeToElement(
                    new { wavelengthNm = _wavelengthNm, outputEnabled = _outputEnabled },
                    PluginJson.Options),
                started,
                DateTimeOffset.UtcNow);
        }
    }

    private InvocationResult SetWavelength(InvokeRequest request, DateTimeOffset started)
    {
        var wavelength = request.Arguments.GetProperty("wavelengthNm").GetDouble();
        if (wavelength <= 0)
        {
            return Failure(request.RequestId, InvocationErrorCode.InvalidArgument, "Wavelength must be positive (nm).", started);
        }

        lock (_gate) { _wavelengthNm = wavelength; }
        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(new { }, PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private InvocationResult SetOutput(InvokeRequest request, DateTimeOffset started)
    {
        var enabled = request.Arguments.GetProperty("enabled").GetBoolean();
        lock (_gate) { _outputEnabled = enabled; }
        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(new { }, PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private async Task<InvocationResult?> BeforeOperation(string requestId, DateTimeOffset started, CancellationToken cancellationToken)
    {
        if (_fixedDelayMs > 0)
        {
            await Task.Delay(_fixedDelayMs, cancellationToken);
        }

        if (_failNextCount > 0)
        {
            _failNextCount--;
            return Failure(requestId, InvocationErrorCode.DriverError, "Injected driver failure.", started);
        }

        if (EffectiveState() == SdkDeviceState.Offline)
        {
            return Failure(requestId, InvocationErrorCode.Offline, "Laser is offline.", started);
        }

        return null;
    }

    private SdkDeviceState EffectiveState() => _forceOffline ? SdkDeviceState.Offline : _state;

    private static InvocationResult Failure(string requestId, InvocationErrorCode code, string message, DateTimeOffset started) =>
        InvocationResult.Failed(requestId, new InvocationError(code, message), started, DateTimeOffset.UtcNow);

    private static int ReadInt(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), out var value) ? value : 0;
    private static bool ReadBool(string name) => bool.TryParse(Environment.GetEnvironmentVariable(name), out var value) && value;
}
