using Device.Contracts.Common;
using Device.Server.Audit;
using Microsoft.Extensions.Logging;

namespace Device.Server.Tests;

public sealed class LoggingDeviceCommandAuditorTests
{
    [Fact]
    public void Mirrors_entries_into_logger_and_inner_auditor()
    {
        var inner = new InMemoryDeviceCommandAuditor();
        var logger = new RecordingLogger();
        var auditor = new LoggingDeviceCommandAuditor(inner, logger);

        auditor.Record(new DeviceCommandAuditEntry(
            DateTimeOffset.UtcNow, "PM-01", "PM-01", "IOpticalPowerMeter", "ReadPower",
            Success: true, DeviceErrorCode.None, Message: null, DurationMs: 12.3, RequestId: "req-1"));
        auditor.Record(new DeviceCommandAuditEntry(
            DateTimeOffset.UtcNow, "PM-01", "PM-01", "IOpticalPowerMeter", "ReadPower",
            Success: false, DeviceErrorCode.Timeout, Message: "device timed out", DurationMs: 99.8, RequestId: "req-2"));

        Assert.Equal(2, inner.GetRecent().Count);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("OK"));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("FAILED"));
        Assert.Contains(logger.Entries, e => e.Message.Contains("device timed out"));
    }

    [Fact]
    public void Works_without_logger()
    {
        var inner = new InMemoryDeviceCommandAuditor();
        var auditor = new LoggingDeviceCommandAuditor(inner, logger: null);

        auditor.Record(new DeviceCommandAuditEntry(
            DateTimeOffset.UtcNow, "PM-01", "PM-01", "IOpticalPowerMeter", "ReadPower",
            Success: true, DeviceErrorCode.None, Message: null, DurationMs: 5, RequestId: null));

        Assert.Single(inner.GetRecent());
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
