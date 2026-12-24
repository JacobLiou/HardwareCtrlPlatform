using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;

namespace Udl.Optical.Driver;

public sealed class UdlOpticalDriver : IDriverImplementation
{
    private readonly IUdlBackend _backend;
    private readonly object _gate = new();
    private readonly Dictionary<string, TrackedState> _states = new(StringComparer.OrdinalIgnoreCase);

    public UdlOpticalDriver(IUdlBackend backend)
    {
        _backend = backend;
    }

    public Task<SdkDriverLifecycleResult> ConnectAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        if (!_backend.IsOpen)
        {
            return Task.FromResult(SdkDriverLifecycleResult.Failed(
                SdkDeviceState.Fault,
                "UDL engine session is not open."));
        }

        StateFor(instance).State = SdkDeviceState.Online;
        return Task.FromResult(SdkDriverLifecycleResult.Connected("UDL-COM connected"));
    }

    public Task<SdkDriverLifecycleResult> DisconnectAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        StateFor(instance).State = SdkDeviceState.Offline;
        return Task.FromResult(SdkDriverLifecycleResult.Disconnected("UDL-COM offline"));
    }

    public Task<SdkDriverHealthSnapshot> GetHealthAsync(SdkDriverInstance instance, CancellationToken cancellationToken)
    {
        var state = StateFor(instance).State;
        return Task.FromResult(new SdkDriverHealthSnapshot(
            state,
            _backend.IsOpen && state == SdkDeviceState.Online,
            _backend.IsOpen ? $"UDL-COM {instance.DeviceModel}" : "UDL engine closed",
            DateTimeOffset.UtcNow));
    }

    public Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        SdkDriverInstance instance,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        if (StateFor(instance).State == SdkDeviceState.Offline)
        {
            return Task.FromResult(Failure(request.RequestId, InvocationErrorCode.Offline, "UDL device is offline. Call ConnectAsync first.", started));
        }

        try
        {
            return request.ActionId switch
            {
                "health.read" => Task.FromResult(ReadHealth(request, instance, started)),
                "power.read" when IsModel(instance, "OpticalPowerMeter") => Task.FromResult(ReadPower(request, instance, started)),
                "wavelength.set" when IsModel(instance, "OpticalPowerMeter") || IsModel(instance, "LaserSource") => Task.FromResult(SetWavelength(request, instance, started)),
                "output.set" when IsModel(instance, "LaserSource") => Task.FromResult(SetOutput(request, instance, started)),
                "path.switch" when IsModel(instance, "OpticalSwitch") => Task.FromResult(SwitchPath(request, instance, started)),
                "state.read" when IsModel(instance, "LaserSource") || IsModel(instance, "OpticalSwitch") => Task.FromResult(ReadState(request, instance, started)),
                _ => Task.FromResult(Failure(request.RequestId, InvocationErrorCode.NotSupported, $"Unsupported action {request.ActionId} for {instance.DeviceModel}.", started))
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        {
            var code = ex.Message.StartsWith("UDL ", StringComparison.Ordinal)
                ? InvocationErrorCode.DriverError
                : InvocationErrorCode.InvalidArgument;
            return Task.FromResult(Failure(request.RequestId, code, ex.Message, started));
        }
        catch (Exception ex)
        {
            return Task.FromResult(Failure(request.RequestId, InvocationErrorCode.CommunicationError, ex.Message, started));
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
            var state = StateFor(instance).State.ToString().ToLowerInvariant();
            yield return new DriverEventEnvelope(
                instance.InstanceId,
                "health.changed",
                JsonSerializer.SerializeToElement(new { state }, PluginJson.Options),
                DateTimeOffset.UtcNow);
        }
    }

    private InvocationResult ReadHealth(InvokeRequest request, SdkDriverInstance instance, DateTimeOffset started)
    {
        var state = StateFor(instance).State;
        var healthy = _backend.IsOpen && state == SdkDeviceState.Online;
        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(
                new
                {
                    state = state.ToString(),
                    isHealthy = healthy,
                    message = _backend.IsOpen ? $"UDL-COM {instance.DeviceModel}" : "UDL engine closed",
                    checkedAt = DateTimeOffset.UtcNow
                },
                PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private InvocationResult ReadPower(InvokeRequest request, SdkDriverInstance instance, DateTimeOffset started)
    {
        var channel = request.Arguments.GetProperty("channel").GetInt32();
        if (channel < 0)
        {
            return Failure(request.RequestId, InvocationErrorCode.InvalidArgument, "Channel must be >= 0.", started);
        }

        _backend.OpmGetPower(channel, out var power);
        if (!_backend.TryGetLastError(out var error))
        {
            return Failure(request.RequestId, InvocationErrorCode.DriverError, error, started);
        }

        _backend.OpmGetWavelength(channel, out var wavelength);
        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(
                new { value = power, unit = "dBm", wavelengthNm = wavelength > 0 ? wavelength : (double?)null },
                PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private InvocationResult SetWavelength(InvokeRequest request, SdkDriverInstance instance, DateTimeOffset started)
    {
        var wavelength = request.Arguments.GetProperty("wavelengthNm").GetDouble();
        if (wavelength <= 0)
        {
            return Failure(request.RequestId, InvocationErrorCode.InvalidArgument, "Wavelength must be positive (nm).", started);
        }

        var channel = ParseResourceId(instance.ResourceKey);
        if (IsModel(instance, "OpticalPowerMeter"))
        {
            _backend.OpmSetWavelength(channel, wavelength);
        }
        else
        {
            _backend.TlsSetWavelength(channel, wavelength);
        }

        if (!_backend.TryGetLastError(out var error))
        {
            return Failure(request.RequestId, InvocationErrorCode.DriverError, error, started);
        }

        StateFor(instance).WavelengthNm = wavelength;
        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(new { }, PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private InvocationResult SetOutput(InvokeRequest request, SdkDriverInstance instance, DateTimeOffset started)
    {
        var enabled = request.Arguments.GetProperty("enabled").GetBoolean();
        _backend.TlsSetOutputEnable(ParseResourceId(instance.ResourceKey), enabled ? 1 : 0);
        if (!_backend.TryGetLastError(out var error))
        {
            return Failure(request.RequestId, InvocationErrorCode.DriverError, error, started);
        }

        StateFor(instance).OutputEnabled = enabled;
        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(new { }, PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private InvocationResult SwitchPath(InvokeRequest request, SdkDriverInstance instance, DateTimeOffset started)
    {
        var inputPort = request.Arguments.GetProperty("inputPort").GetInt32();
        var outputPort = request.Arguments.GetProperty("outputPort").GetInt32();
        if (inputPort < 0 || outputPort < 0)
        {
            return Failure(request.RequestId, InvocationErrorCode.InvalidArgument, "Ports must be >= 0.", started);
        }

        _backend.OswSetSwitchPosition(ParseResourceId(instance.ResourceKey), inputPort, outputPort);
        if (!_backend.TryGetLastError(out var error))
        {
            return Failure(request.RequestId, InvocationErrorCode.DriverError, error, started);
        }

        var state = StateFor(instance);
        state.InputPort = inputPort;
        state.OutputPort = outputPort;
        return InvocationResult.Succeeded(
            request.RequestId,
            JsonSerializer.SerializeToElement(new { inputPort, outputPort }, PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private InvocationResult ReadState(InvokeRequest request, SdkDriverInstance instance, DateTimeOffset started)
    {
        var state = StateFor(instance);
        return InvocationResult.Succeeded(
            request.RequestId,
            IsModel(instance, "LaserSource")
                ? JsonSerializer.SerializeToElement(
                    new { wavelengthNm = state.WavelengthNm, outputEnabled = state.OutputEnabled },
                    PluginJson.Options)
                : JsonSerializer.SerializeToElement(
                    new { inputPort = state.InputPort, outputPort = state.OutputPort },
                    PluginJson.Options),
            started,
            DateTimeOffset.UtcNow);
    }

    private TrackedState StateFor(SdkDriverInstance instance)
    {
        lock (_gate)
        {
            if (!_states.TryGetValue(instance.InstanceId, out var state))
            {
                state = new TrackedState();
                _states[instance.InstanceId] = state;
            }

            return state;
        }
    }

    private static bool IsModel(SdkDriverInstance instance, string model) =>
        string.Equals(instance.DeviceModel, model, StringComparison.OrdinalIgnoreCase);

    private static int ParseResourceId(string? resourceId) =>
        int.TryParse(resourceId?.Trim(), out var value) ? value : 0;

    private static InvocationResult Failure(string requestId, InvocationErrorCode code, string message, DateTimeOffset started) =>
        InvocationResult.Failed(requestId, new InvocationError(code, message), started, DateTimeOffset.UtcNow);

    private sealed class TrackedState
    {
        public SdkDeviceState State { get; set; } = SdkDeviceState.Online;
        public double WavelengthNm { get; set; } = 1550;
        public bool OutputEnabled { get; set; }
        public int InputPort { get; set; } = 1;
        public int OutputPort { get; set; } = 1;
    }
}
