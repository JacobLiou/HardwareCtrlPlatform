using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Station.Observability;

/// <summary>
/// Date-rolled plain-text file logger provider: one <c>{prefix}-yyyyMMdd.log</c> per local day,
/// append + flush per line (crash-safe), retention sweep on day rollover. BCL only, no Serilog —
/// logging must never crash the station, so all IO failures drop the line and retry on the next write.
/// </summary>
public sealed class StationFileLoggerProvider(
    IOptions<StationLogOptions> options,
    TimeProvider? timeProvider = null) : ILoggerProvider
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly StationLogFileWriter _writer = new(options.Value, timeProvider ?? TimeProvider.System);

    public ILogger CreateLogger(string categoryName) => new StationFileLogger(categoryName, _writer, _timeProvider);

    public void Dispose() => _writer.Dispose();
}

internal sealed class StationFileLogger(
    string categoryName,
    StationLogFileWriter writer,
    TimeProvider timeProvider) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && writer.Enabled;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var message = formatter(state, exception);
        var builder = new StringBuilder(128 + (message?.Length ?? 0));
        builder.Append(FormatTimestamp(timeProvider.GetLocalNow()))
            .Append(' ').Append(LevelAbbreviation(logLevel))
            .Append(' ').Append(categoryName)
            .Append(' ').Append(string.IsNullOrEmpty(message) ? string.Empty : message);
        if (exception is not null)
        {
            builder.AppendLine();
            builder.Append("   ").Append(exception.ToString().Replace(Environment.NewLine, Environment.NewLine + "   "));
        }

        writer.Write(builder.ToString());
    }

    private static string LevelAbbreviation(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "???"
    };

    private static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff");
}

/// <summary>
/// Shared file writer behind every logger the provider hands out: one open append stream for the
/// current local day, lock-serialized, reopened (with a retention sweep) on day rollover.
/// </summary>
internal sealed class StationLogFileWriter(StationLogOptions options, TimeProvider timeProvider) : IDisposable
{
    private readonly object _gate = new();
    private StreamWriter? _writer;

    /// <summary>File currently being appended to; null before the first write of a day.</summary>
    public string? CurrentFilePath { get; private set; }

    public bool Enabled => options.Enabled;

    public void Write(string line)
    {
        if (!options.Enabled)
        {
            return;
        }

        lock (_gate)
        {
            var now = timeProvider.GetLocalNow();
            try
            {
                EnsureOpen_NoLock(now);
                _writer!.WriteLine(line);
            }
            catch (IOException)
            {
                // Disk full / file locked: drop this line, reopen on the next write.
                Close_NoLock();
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            Close_NoLock();
        }
    }

    private void EnsureOpen_NoLock(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(now.LocalDateTime);
        if (_writer is not null && CurrentFilePath is not null)
        {
            if (Path.GetFileName(CurrentFilePath) == FileName(day))
            {
                return;
            }

            Close_NoLock();
        }

        var directory = ResolveDirectory(options);
        System.IO.Directory.CreateDirectory(directory);
        CurrentFilePath = Path.Combine(directory, FileName(day));
        _writer = new StreamWriter(
            // FileShare.ReadWrite: lets tools (notepad, tail, tests) read the log while it is open.
            new FileStream(CurrentFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };

        SweepRetention_NoLock(directory, now);
    }

    private void Close_NoLock()
    {
        _writer?.Dispose();
        _writer = null;
        CurrentFilePath = null;
    }

    private void SweepRetention_NoLock(string directory, DateTimeOffset now)
    {
        if (options.RetentionDays <= 0)
        {
            return;
        }

        try
        {
            var oldestAllowed = DateOnly.FromDateTime(now.LocalDateTime.Date.AddDays(-options.RetentionDays));
            foreach (var file in System.IO.Directory.EnumerateFiles(directory, $"{options.FilePrefix}-*.log"))
            {
                if (TryParseDate(Path.GetFileName(file), out var fileDate) && fileDate < oldestAllowed)
                {
                    File.Delete(file);
                }
            }
        }
        catch (IOException)
        {
            // Cleanup is best-effort; never fail a log write for it.
        }
    }

    private string FileName(DateOnly day) => $"{options.FilePrefix}-{day:yyyyMMdd}.log";

    /// <summary>Parses the trailing <c>yyyyMMdd</c> out of <c>{prefix}-yyyyMMdd.log</c>.</summary>
    internal static bool TryParseDate(string fileName, out DateOnly date)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var separator = name.LastIndexOf('-');
        if (separator >= 0
            && DateOnly.TryParseExact(name[(separator + 1)..], "yyyyMMdd", out date))
        {
            return true;
        }

        date = default;
        return false;
    }

    private static string ResolveDirectory(StationLogOptions options) =>
        !string.IsNullOrWhiteSpace(options.LogDirectory) && Path.IsPathRooted(options.LogDirectory)
            ? options.LogDirectory
            : Path.Combine(AppContext.BaseDirectory, options.LogDirectory is { Length: > 0 } dir ? dir : "logs");
}
