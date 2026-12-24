using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;

namespace Native.InlinePowerMeter.Driver;

public sealed class InlinePowerMeterDriver : IDriverImplementation
{
    private const double FingerprintPowerDbm = -11.0;
    private readonly object _gate = new();
    private double _wavelengthNm = 1550;
    private SdkDeviceState _state = SdkDeviceState.Offline;

    public Task<SdkDriverLifecycleResult> ConnectAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        lock (_gate) { _state = SdkDeviceState.Online; }
        return Task.FromResult(SdkDriverLifecycleResult.Connected("CUSTOM-INLINE connected"));
    }

    public Task<SdkDriverLifecycleResult> DisconnectAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        lock (_gate) { _state = SdkDeviceState.Offline; }
        return Task.FromResult(SdkDriverLifecycleResult.Disconnected("CUSTOM-INLINE offline"));
    }

    public Task<SdkDriverHealthSnapshot> GetHealthAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        var state = EffectiveState();
        return Task.FromResult(new SdkDriverHealthSnapshot(
            state,
            state == SdkDeviceState.Online,
            state == SdkDeviceState.Online ? "CUSTOM-INLINE connected" : "CUSTOM-INLINE offline",
            DateTimeOffset.UtcNow));
    }

    public Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        SdkDriverInstance instance,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        if (EffectiveState() == SdkDeviceState.Offline)
        {
            return Task.FromResult(Failure(request.RequestId, InvocationErrorCode.Offline, "Custom driver is not connected. Call ConnectAsync first.", started));
        }

        try
        {
            return request.ActionId switch
            {
                "power.read" => Task.FromResult(ReadPower(request, started)),
                "wavelength.set" => Task.FromResult(SetWavelength(request, started)),
                _ => Task.FromResult(Failure(request.RequestId, InvocationErrorCode.NotSupported, $"Unsupported action {request.ActionId}.", started))
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        {
            return Task.FromResult(Failure(request.RequestId, InvocationErrorCode.InvalidArgument, ex.Message, started));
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

    private InvocationResult ReadPower(InvokeRequest request, DateTimeOffset started)
    {
        var channel = request.Arguments.GetProperty("channel").GetInt32();
        if (channel < 0)
        {
            return Failure(request.RequestId, InvocationErrorCode.InvalidArgument, "Channel must be >= 0.", started);
        }

        lock (_gate)
        {
            var value = FingerprintPowerDbm + (_wavelengthNm - 1550) * 0.001;
            return InvocationResult.Succeeded(
                request.RequestId,
                JsonSerializer.SerializeToElement(
                    new { value, unit = "dBm", wavelengthNm = _wavelengthNm },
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

    private SdkDeviceState EffectiveState()
    {
        lock (_gate)
        {
            return _state;
        }
    }

    private static InvocationResult Failure(string requestId, InvocationErrorCode code, string message, DateTimeOffset started) =>
        InvocationResult.Failed(requestId, new InvocationError(code, message), started, DateTimeOffset.UtcNow);
}
