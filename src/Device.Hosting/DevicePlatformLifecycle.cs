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
        List<string>? failures = null;
        foreach (var definition in definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!runtime.Registry.TryGet(definition.DeviceId, out var device) || device is not IDeviceConnection connection)
            {
                continue;
            }

            try
            {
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
                    (failures ??= []).Add($"'{definition.DeviceId}': {result.ErrorCode} {result.Message}");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // One crashed driver must not hide the state of the remaining devices.
                logger?.LogError(ex, "Device {DeviceId} connect THREW", definition.DeviceId);
                (failures ??= []).Add($"'{definition.DeviceId}': {ex.Message}");
            }
        }

        if (failures is { Count: > 0 })
        {
            throw new InvalidOperationException(
                "Device connect failed for " + string.Join("; ", failures) +
                ". Fix the device(s) and restart the station.");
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
