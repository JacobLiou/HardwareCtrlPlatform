using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Device.DriverHost;

public sealed class RemoteDriverEndpoint : IDriverEndpoint, IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly string _driverId;
    private readonly string _driverVersion;
    private readonly string _contractVersion;
    private readonly TimeSpan _connectionTimeout;
    private readonly TimeSpan _heartbeatInterval;
    private readonly SemaphoreSlim _openLock = new(1, 1);
    private readonly CancellationTokenSource _heartbeatCts = new();
    private Task? _heartbeatTask;
    private bool _opened;
    private bool _disposed;
    private DateTimeOffset? _lastHeartbeatUtc;
    private string? _lastTransportError;

    public RemoteDriverEndpoint(
        string pipeName,
        string driverId,
        string driverVersion,
        string contractVersion = PluginContractVersion.Current,
        TimeSpan? connectionTimeout = null,
        TimeSpan? heartbeatInterval = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(driverId);
        ArgumentException.ThrowIfNullOrWhiteSpace(driverVersion);
        _pipeName = pipeName;
        _driverId = driverId;
        _driverVersion = driverVersion;
        _contractVersion = contractVersion;
        _connectionTimeout = connectionTimeout ?? TimeSpan.FromSeconds(1);
        _heartbeatInterval = heartbeatInterval ?? TimeSpan.FromSeconds(1);
    }

    public DateTimeOffset? LastHeartbeatUtc => _lastHeartbeatUtc;
    public string? LastTransportError => _lastTransportError;

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _openLock.WaitAsync(cancellationToken);
        try
        {
            if (_opened)
            {
                return;
            }

            _lastHeartbeatUtc = await RequestAsync<DateTimeOffset>(
                DriverProtocol.Heartbeat,
                DriverProtocol.Heartbeat,
                null,
                cancellationToken);
            _lastTransportError = null;
            _opened = true;
            _heartbeatTask = HeartbeatLoopAsync(_heartbeatCts.Token);
        }
        finally
        {
            _openLock.Release();
        }
    }

    public async Task<DriverLifecycleResult> ConnectAsync(
        DeviceInstance instance,
        CancellationToken cancellationToken)
    {
        try
        {
            await OpenAsync(cancellationToken);
            return await RequestAsync<DriverLifecycleResult>(
                DriverProtocol.Connect,
                DriverProtocol.LifecycleResult,
                new DriverInstanceRequest(instance.Definition.InstanceId),
                cancellationToken);
        }
        catch (Exception ex)
        {
            return DriverLifecycleResult.Failed(DeviceInstanceState.Fault, ex.Message);
        }
    }

    public async Task<DriverLifecycleResult> DisconnectAsync(
        DeviceInstance instance,
        CancellationToken cancellationToken)
    {
        try
        {
            return await RequestAsync<DriverLifecycleResult>(
                DriverProtocol.Disconnect,
                DriverProtocol.LifecycleResult,
                new DriverInstanceRequest(instance.Definition.InstanceId),
                cancellationToken);
        }
        catch (Exception ex)
        {
            return DriverLifecycleResult.Failed(DeviceInstanceState.Fault, ex.Message);
        }
    }

    public async Task<DriverHealthSnapshot> GetHealthAsync(
        DeviceInstance instance,
        CancellationToken cancellationToken)
    {
        if (_opened && !IsHeartbeatHealthy())
        {
            return new DriverHealthSnapshot(
                DeviceInstanceState.Fault,
                false,
                $"Driver heartbeat is unhealthy: {_lastTransportError}",
                DateTimeOffset.UtcNow);
        }

        try
        {
            await OpenAsync(cancellationToken);
            return await RequestAsync<DriverHealthSnapshot>(
                DriverProtocol.Health,
                DriverProtocol.HealthResult,
                new DriverInstanceRequest(instance.Definition.InstanceId),
                cancellationToken);
        }
        catch (Exception ex)
        {
            return new DriverHealthSnapshot(
                DeviceInstanceState.Fault,
                false,
                ex.Message,
                DateTimeOffset.UtcNow);
        }
    }

    public async Task<InvocationResult> InvokeAsync(
        InvokeRequest request,
        DeviceInstance instance,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        if (_opened && !IsHeartbeatHealthy())
        {
            return HostUnavailable(request.RequestId, started, _lastTransportError ?? "Heartbeat is unhealthy.");
        }

        try
        {
            await OpenAsync(cancellationToken);
            return await RequestAsync<InvocationResult>(
                DriverProtocol.Invoke,
                DriverProtocol.InvocationResult,
                request,
                cancellationToken);
        }
        catch (DriverTransportException ex) when (ex.RemoteError)
        {
            return InvocationResult.Failed(
                request.RequestId,
                new InvocationError(InvocationErrorCode.DriverError, ex.Message),
                started,
                DateTimeOffset.UtcNow);
        }
        catch (DriverTransportException ex) when (!ex.WasDispatched)
        {
            return HostUnavailable(request.RequestId, started, ex.Message);
        }
        catch (Exception ex)
        {
            return InvocationResult.Indeterminate(
                request.RequestId,
                new InvocationError(InvocationErrorCode.CommunicationError, ex.Message),
                started,
                DateTimeOffset.UtcNow);
        }
    }

    public async Task<InvocationResult> CancelAsync(
        CancelInvocationRequest request,
        DeviceInstance instance,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        try
        {
            return await RequestAsync<InvocationResult>(
                DriverProtocol.Cancel,
                DriverProtocol.InvocationResult,
                request,
                cancellationToken);
        }
        catch (DriverTransportException ex) when (!ex.WasDispatched)
        {
            return HostUnavailable(request.RequestId, started, ex.Message);
        }
        catch (Exception ex)
        {
            return InvocationResult.Indeterminate(
                request.RequestId,
                new InvocationError(InvocationErrorCode.CommunicationError, ex.Message),
                started,
                DateTimeOffset.UtcNow);
        }
    }

    public async IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(
        DeviceInstance instance,
        IReadOnlyCollection<string> eventIds,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await OpenAsync(cancellationToken);
        await using var stream = await OpenStreamAsync(cancellationToken);
        var messageId = Guid.NewGuid().ToString("N");
        var request = new DriverSubscriptionRequest(instance.Definition.InstanceId, eventIds);
        await DriverWireTransport.WriteAsync(
            stream,
            new DriverWireMessage(
                messageId,
                DriverProtocol.Subscribe,
                JsonSerializer.SerializeToElement(request, PluginJson.Options)),
            cancellationToken);
        var acknowledgement = await DriverWireTransport.ReadAsync(stream, cancellationToken);
        if (acknowledgement.Kind == DriverProtocol.Error)
        {
            throw new DriverTransportException(
                acknowledgement.Error ?? "Subscription failed.",
                wasDispatched: true,
                remoteError: true);
        }

        if (acknowledgement.Kind != DriverProtocol.Subscribed || acknowledgement.MessageId != messageId)
        {
            throw new DriverTransportException("Invalid subscription acknowledgement.", wasDispatched: true);
        }

        while (true)
        {
            var message = await DriverWireTransport.ReadAsync(stream, cancellationToken);
            if (message.Kind != DriverProtocol.Event || message.MessageId != messageId)
            {
                throw new DriverTransportException("Unexpected event frame.", wasDispatched: true);
            }

            yield return message.Payload!.Value.Deserialize<DriverEventEnvelope>(PluginJson.Options)!;
        }
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        await RequestAsync<object?>(
            DriverProtocol.Shutdown,
            DriverProtocol.Shutdown,
            null,
            cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _heartbeatCts.Cancel();
        if (_heartbeatTask is not null)
        {
            try
            {
                await _heartbeatTask;
            }
            catch (OperationCanceledException)
            {
            }
        }

        _heartbeatCts.Dispose();
        _openLock.Dispose();
    }

    private async Task<T> RequestAsync<T>(
        string kind,
        string expectedResponseKind,
        object? payload,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        var dispatched = false;
        try
        {
            await using var stream = await OpenStreamAsync(cancellationToken);
            var messageId = Guid.NewGuid().ToString("N");
            dispatched = true;
            await DriverWireTransport.WriteAsync(
                stream,
                new DriverWireMessage(
                    messageId,
                    kind,
                    payload is null ? null : JsonSerializer.SerializeToElement(payload, PluginJson.Options)),
                cancellationToken);
            var response = await DriverWireTransport.ReadAsync(stream, cancellationToken);
            if (response.Kind == DriverProtocol.Error)
            {
                throw new DriverTransportException(
                    response.Error ?? "Driver returned an error.",
                    wasDispatched: true,
                    remoteError: true);
            }

            if (response.Kind != expectedResponseKind || response.MessageId != messageId)
            {
                throw new DriverTransportException(
                    $"Unexpected response kind or MessageId: {response.Kind}/{response.MessageId}.",
                    wasDispatched: true);
            }

            if (response.Payload is null)
            {
                return default!;
            }

            return response.Payload.Value.Deserialize<T>(PluginJson.Options)
                ?? throw new DriverTransportException("The response payload was empty.", wasDispatched: true);
        }
        catch (DriverTransportException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DriverTransportException(ex.Message, dispatched, innerException: ex);
        }
    }

    private async Task<NamedPipeClientStream> OpenStreamAsync(CancellationToken cancellationToken)
    {
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_connectionTimeout != Timeout.InfiniteTimeSpan)
        {
            connectCts.CancelAfter(_connectionTimeout);
        }

        var stream = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        try
        {
            await stream.ConnectAsync(connectCts.Token);
            var handshake = new DriverHandshake(
                DriverProtocol.CurrentVersion,
                _contractVersion,
                _driverId,
                _driverVersion);
            var messageId = Guid.NewGuid().ToString("N");
            await DriverWireTransport.WriteAsync(
                stream,
                new DriverWireMessage(
                    messageId,
                    DriverProtocol.Handshake,
                    JsonSerializer.SerializeToElement(handshake, PluginJson.Options)),
                connectCts.Token);
            var response = await DriverWireTransport.ReadAsync(stream, connectCts.Token);
            if (response.Kind == DriverProtocol.Error)
            {
                throw new DriverTransportException(
                    response.Error ?? "Driver handshake failed.",
                    wasDispatched: false,
                    remoteError: true);
            }

            if (response.Kind != DriverProtocol.Handshake || response.MessageId != messageId)
            {
                throw new DriverTransportException("Invalid driver handshake response.", wasDispatched: false);
            }

            var responseHandshake = response.Payload!.Value.Deserialize<DriverHandshake>(PluginJson.Options)!;
            if (responseHandshake.ProtocolVersion != DriverProtocol.CurrentVersion ||
                responseHandshake.ContractVersion != _contractVersion ||
                responseHandshake.DriverId != _driverId ||
                responseHandshake.DriverVersion != _driverVersion)
            {
                throw new DriverTransportException("Driver handshake identity mismatch.", wasDispatched: false);
            }

            return stream;
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_heartbeatInterval, cancellationToken);
                _lastHeartbeatUtc = await RequestAsync<DateTimeOffset>(
                    DriverProtocol.Heartbeat,
                    DriverProtocol.Heartbeat,
                    null,
                    cancellationToken);
                _lastTransportError = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _lastTransportError = ex.Message;
            }
        }
    }

    private bool IsHeartbeatHealthy() =>
        !_opened ||
        (_lastTransportError is null &&
            _lastHeartbeatUtc is not null &&
            DateTimeOffset.UtcNow - _lastHeartbeatUtc.Value <= _heartbeatInterval * 3);

    private static InvocationResult HostUnavailable(
        string requestId,
        DateTimeOffset startedAtUtc,
        string message) =>
        InvocationResult.Failed(
            requestId,
            new InvocationError(InvocationErrorCode.HostUnavailable, message),
            startedAtUtc,
            DateTimeOffset.UtcNow);

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
