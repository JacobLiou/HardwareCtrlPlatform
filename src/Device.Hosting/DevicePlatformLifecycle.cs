using Device.Contracts.Common;
using Device.Drivers.Udl;
using Device.Server.Execution;
using Microsoft.Extensions.Logging;

namespace Device.Hosting;

public interface IDevicePlatformLifecycle
{
    Task ConnectAllAsync(CancellationToken cancellationToken = default);

    /// <param name="forceCloseUdlSession">
    /// When true (host shutdown), also dispose the process-wide <see cref="UdlEngineSession"/>.
    /// Per-device Disconnect never tears down the shared session.
    /// </param>
    Task DisconnectAllAsync(CancellationToken cancellationToken = default, bool forceCloseUdlSession = false);
}

public sealed class DevicePlatformLifecycle(
    InProcessDeviceRuntime runtime,
    ILogger<DevicePlatformLifecycle>? logger = null) : IDevicePlatformLifecycle
{
    public async Task ConnectAllAsync(CancellationToken cancellationToken = default)
    {
        var definitions = runtime.Registry.ListDefinitions();
        logger?.LogInformation("Connecting {Count} device(s)…", definitions.Count);
        foreach (var definition in definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!runtime.Registry.TryGet(definition.DeviceId, out var device) || device is not IDeviceConnection connection)
            {
                continue;
            }

            var result = await connection.ConnectAsync(cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                logger?.LogInformation("Device {DeviceId} connected", definition.DeviceId);
            }
            else
            {
                logger?.LogError(
                    "Device {DeviceId} connect FAILED: {ErrorCode} {Message}",
                    definition.DeviceId, result.ErrorCode, result.Message);
                throw new InvalidOperationException(
                    $"Connect failed for '{definition.DeviceId}': {result.ErrorCode} {result.Message}");
            }
        }
    }

    public async Task DisconnectAllAsync(CancellationToken cancellationToken = default, bool forceCloseUdlSession = false)
    {
        foreach (var definition in runtime.Registry.ListDefinitions())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!runtime.Registry.TryGet(definition.DeviceId, out var device) || device is not IDeviceConnection connection)
            {
                continue;
            }

            var result = await connection.DisconnectAsync(cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                logger?.LogInformation("Device {DeviceId} disconnected", definition.DeviceId);
            }
            else
            {
                logger?.LogWarning(
                    "Device {DeviceId} disconnect FAILED: {ErrorCode} {Message}",
                    definition.DeviceId, result.ErrorCode, result.Message);
            }
        }

        if (forceCloseUdlSession)
        {
            logger?.LogInformation("Force-closing shared UDL session");
            UdlEngineSession.ForceCloseShared();
        }
    }
}
