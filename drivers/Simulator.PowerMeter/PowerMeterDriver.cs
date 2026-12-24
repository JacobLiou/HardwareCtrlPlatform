using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;

namespace Simulator.PowerMeter.Driver;

public sealed class PowerMeterDriver : IDriverImplementation
{
    private readonly object _gate = new();
    private readonly int _fixedDelayMs = ReadInt("SIMULATOR_FIXED_DELAY_MS");
    private readonly bool _corruptReading = ReadBool("SIMULATOR_CORRUPT_POWER_READING");
    private readonly bool _forceOffline = ReadBool("SIMULATOR_FORCE_OFFLINE");
    private int _failNextCount = ReadInt("SIMULATOR_FAIL_NEXT_COUNT");
    private double _wavelengthNm = 1550;
    private double _powerDbm = -10;
    private SdkDeviceState _state = SdkDeviceState.Online;

    public Task<SdkDriverLifecycleResult> ConnectAsync(
        SdkDriverInstance instance,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _state = SdkDeviceState.Online;
        }

        return Task.FromResult(SdkDriverLifecycleResult.Connected("simulator connected"));
    }

    public Task<SdkDriverLifecycleResult> DisconnectAsync(
        SdkDriverInstance instance,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _state = SdkDeviceState.Offline;
        }

        return Task.FromResult(SdkDriverLifecycleResult.Disconnected("simulator disconnected"));
    }

    public Task<SdkDriverHealthSnapshot> GetHealthAsync(
        SdkDriverInstance instance,
        CancellationToken cancellationToken)
    {
        var state = EffectiveState();
        return Task.FromResult(new SdkDriverHealthSnapshot(
            state,
            state == SdkDeviceState.Online,
            $"simulator {state}",
            DateTimeOffset.UtcNow));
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
                "power.read" => ReadPower(request, started),
                "wavelength.set" => SetWavelength(request, started),
                _ => Failure(
                    request.RequestId,
                    InvocationErrorCode.NotSupported,
                    $"Unsupported action {request.ActionId}.",
                    started)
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
        Task.FromResult(InvocationResult.Cancelled(
            request.RequestId,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow));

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
            if (_corruptReading)
            {
                return Failure(
                    request.RequestId,
                    InvocationErrorCode.DriverError,
                    "CorruptPowerReading produced NaN; JSON numeric output is rejected.",
                    started);
            }

            return InvocationResult.Succeeded(
                request.RequestId,
                JsonSerializer.SerializeToElement(
                    new
                    {
                        value = _powerDbm,
                        unit = "dBm",
                        wavelengthNm = _wavelengthNm
                    },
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

        lock (_gate)
        {
            _wavelengthNm = wavelength;
        }

        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(new { }, PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private async Task<InvocationResult?> BeforeOperation(
        string requestId,
        DateTimeOffset started,
        CancellationToken cancellationToken)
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
            return Failure(requestId, InvocationErrorCode.Offline, "Simulator is offline.", started);
        }

        return null;
    }

    private SdkDeviceState EffectiveState()
    {
        if (_forceOffline)
        {
            return SdkDeviceState.Offline;
        }

        lock (_gate)
        {
            return _state;
        }
    }

    private static InvocationResult Failure(
        string requestId,
        InvocationErrorCode code,
        string message,
        DateTimeOffset started) =>
        InvocationResult.Failed(
            requestId,
            new InvocationError(code, message),
            started,
            DateTimeOffset.UtcNow);

    private static int ReadInt(string name) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var value) ? value : 0;

    private static bool ReadBool(string name) =>
        bool.TryParse(Environment.GetEnvironmentVariable(name), out var value) && value;
}
