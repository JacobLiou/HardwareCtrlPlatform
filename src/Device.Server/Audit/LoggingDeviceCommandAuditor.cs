using Device.Contracts.Common;
using Microsoft.Extensions.Logging;

namespace Device.Server.Audit;

/// <summary>
/// Decorator that mirrors every command audit entry into structured logging (file log on a
/// station host), so field troubleshooting gets a persistent "who ran what, when, with what
/// result" trail next to the in-memory ring buffer.
/// </summary>
public sealed class LoggingDeviceCommandAuditor(
    IDeviceCommandAuditor inner,
    ILogger? logger = null) : IDeviceCommandAuditor
{
    public void Record(DeviceCommandAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        inner.Record(entry);
        if (logger is null)
        {
            return;
        }

        if (entry.Success)
        {
            logger.LogInformation(
                "CMD {DeviceId}.{Capability}.{Operation} OK in {DurationMs:F1}ms (req {RequestId})",
                entry.DeviceId, entry.Capability, entry.Operation, entry.DurationMs, entry.RequestId);
        }
        else
        {
            logger.LogWarning(
                "CMD {DeviceId}.{Capability}.{Operation} FAILED {ErrorCode} {Message} ({DurationMs:F1}ms, req {RequestId})",
                entry.DeviceId, entry.Capability, entry.Operation, entry.ErrorCode, entry.Message, entry.DurationMs, entry.RequestId);
        }
    }

    public IReadOnlyList<DeviceCommandAuditEntry> GetRecent(int maxCount = 200) => inner.GetRecent(maxCount);
}
