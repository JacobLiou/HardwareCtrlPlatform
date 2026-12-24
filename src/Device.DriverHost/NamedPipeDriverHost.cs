using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Device.DriverHost;

public sealed record DriverHostOptions(
    string PipeName,
    string DriverId,
    string DriverVersion,
    string ContractVersion = PluginContractVersion.Current,
    string ProtocolVersion = DriverProtocol.CurrentVersion);

public sealed class NamedPipeDriverHost : IDisposable
{
    private readonly DriverHostOptions _options;
    private readonly IDriverEndpoint _driver;
    private readonly IReadOnlyDictionary<string, DeviceInstance> _instances;
    private readonly CancellationTokenSource _stopCts = new();
    private readonly ConcurrentDictionary<int, Task> _clients = new();

    public NamedPipeDriverHost(
        DriverHostOptions options,
        IDriverEndpoint driver,
        IEnumerable<DeviceInstance> instances)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        ArgumentNullException.ThrowIfNull(instances);
        _instances = new Dictionary<string, DeviceInstance>(
            instances.Select(instance => new KeyValuePair<string, DeviceInstance>(
                instance.Definition.InstanceId,
                instance)),
            StringComparer.OrdinalIgnoreCase);
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopCts.Token);
        try
        {
            while (!linked.IsCancellationRequested)
            {
                var stream = CreateServerStream();
                try
                {
                    await stream.WaitForConnectionAsync(linked.Token).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    await stream.DisposeAsync().ConfigureAwait(false);
                    continue;
                }
                catch
                {
                    await stream.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                var task = HandleClientAsync(stream, linked.Token);
                var id = Guid.NewGuid().GetHashCode();
                _clients[id] = task;
                _ = task.ContinueWith(
                    completedTask => _clients.TryRemove(id, out var removed),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }

        await Task.WhenAll(_clients.Values).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _stopCts.Cancel();
        _stopCts.Dispose();
    }

    private NamedPipeServerStream CreateServerStream() =>
        new(
            _options.PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

    private async Task HandleClientAsync(
        NamedPipeServerStream stream,
        CancellationToken cancellationToken)
    {
        await using var _ = stream.ConfigureAwait(false);
        var responseId = Guid.NewGuid().ToString("N");
        try
        {
            var handshakeMessage = await DriverWireTransport.ReadAsync(stream, cancellationToken);
            responseId = handshakeMessage.MessageId;
            if (handshakeMessage.Kind != DriverProtocol.Handshake)
            {
                throw new DriverTransportException("Expected a driver handshake.", wasDispatched: false);
            }

            var handshake = Deserialize<DriverHandshake>(handshakeMessage);
            if (handshake.ProtocolVersion != _options.ProtocolVersion ||
                handshake.ContractVersion != _options.ContractVersion ||
                !string.Equals(handshake.DriverId, _options.DriverId, StringComparison.Ordinal) ||
                !string.Equals(handshake.DriverVersion, _options.DriverVersion, StringComparison.Ordinal))
            {
                throw new DriverTransportException("Driver handshake version or identity mismatch.", wasDispatched: false);
            }

            await WriteAsync(stream, handshakeMessage.MessageId, DriverProtocol.Handshake, handshake, cancellationToken);
            var request = await DriverWireTransport.ReadAsync(stream, cancellationToken);
            responseId = request.MessageId;

            if (request.Kind == DriverProtocol.Shutdown)
            {
                await WriteAsync<object?>(stream, request.MessageId, DriverProtocol.Shutdown, null, cancellationToken);
                _stopCts.Cancel();
                return;
            }

            if (request.Kind == DriverProtocol.Heartbeat)
            {
                await WriteAsync(stream, request.MessageId, DriverProtocol.Heartbeat, DateTimeOffset.UtcNow, cancellationToken);
                return;
            }

            if (request.Kind == DriverProtocol.Subscribe)
            {
                var subscription = Deserialize<DriverSubscriptionRequest>(request);
                var instance = Resolve(subscription.DeviceInstanceId);
                await WriteAsync<object?>(stream, request.MessageId, DriverProtocol.Subscribed, null, cancellationToken);
                await foreach (var envelope in _driver.SubscribeAsync(
                    instance,
                    subscription.EventIds,
                    cancellationToken))
                {
                    await WriteAsync(stream, request.MessageId, DriverProtocol.Event, envelope, cancellationToken);
                }

                return;
            }

            var instanceRequest = Deserialize<DriverInstanceRequest>(request);
            var target = Resolve(instanceRequest.DeviceInstanceId);
            switch (request.Kind)
            {
                case DriverProtocol.Connect:
                    await WriteAsync(
                        stream,
                        request.MessageId,
                        DriverProtocol.LifecycleResult,
                        await _driver.ConnectAsync(target, cancellationToken),
                        cancellationToken);
                    break;
                case DriverProtocol.Disconnect:
                    await WriteAsync(
                        stream,
                        request.MessageId,
                        DriverProtocol.LifecycleResult,
                        await _driver.DisconnectAsync(target, cancellationToken),
                        cancellationToken);
                    break;
                case DriverProtocol.Health:
                    await WriteAsync(
                        stream,
                        request.MessageId,
                        DriverProtocol.HealthResult,
                        await _driver.GetHealthAsync(target, cancellationToken),
                        cancellationToken);
                    break;
                case DriverProtocol.Invoke:
                    var invoke = Deserialize<InvokeRequest>(request);
                    await WriteAsync(
                        stream,
                        request.MessageId,
                        DriverProtocol.InvocationResult,
                        await _driver.InvokeAsync(invoke, target, cancellationToken),
                        cancellationToken);
                    break;
                case DriverProtocol.Cancel:
                    var cancel = Deserialize<CancelInvocationRequest>(request);
                    await WriteAsync(
                        stream,
                        request.MessageId,
                        DriverProtocol.InvocationResult,
                        await _driver.CancelAsync(cancel, target, cancellationToken),
                        cancellationToken);
                    break;
                default:
                    throw new DriverTransportException($"Unsupported message kind '{request.Kind}'.", wasDispatched: true);
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
        {
        }
        catch (Exception ex) when (ex is DriverTransportException or JsonException or KeyNotFoundException)
        {
            if (stream.IsConnected)
            {
                await DriverWireTransport.WriteAsync(
                    stream,
                    new DriverWireMessage(
                        responseId,
                        DriverProtocol.Error,
                        Error: ex.Message),
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private DeviceInstance Resolve(string instanceId) =>
        _instances.TryGetValue(instanceId, out var instance)
            ? instance
            : throw new KeyNotFoundException($"Device instance is not registered in Driver Host: {instanceId}.");

    private static T Deserialize<T>(DriverWireMessage message)
    {
        if (message.Payload is null)
        {
            throw new DriverTransportException($"Message '{message.Kind}' requires a payload.", wasDispatched: true);
        }

        return message.Payload.Value.Deserialize<T>(PluginJson.Options)
            ?? throw new DriverTransportException($"Message '{message.Kind}' has an empty payload.", wasDispatched: true);
    }

    private static Task WriteAsync<T>(
        Stream stream,
        string messageId,
        string kind,
        T payload,
        CancellationToken cancellationToken) =>
        DriverWireTransport.WriteAsync(
            stream,
            new DriverWireMessage(
                messageId,
                kind,
                payload is null ? null : JsonSerializer.SerializeToElement(payload, PluginJson.Options)),
            cancellationToken);
}
