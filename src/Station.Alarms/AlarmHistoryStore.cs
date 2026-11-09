using System.Text.Json;
using System.Text.Json.Serialization;

namespace Station.Alarms;

/// <summary>
/// Alarm history store: in-memory window (newest N) + append-only JSONL persistence
/// (<c>{root}/alarm-history-yyyyMMdd.jsonl</c>, one file per local day, retention sweep on
/// rollover). Mirrors the P9 file-log reliability contract: append + flush per line, IO failures
/// drop the file write (never the in-memory event) and never throw — history must not break the
/// alarm engine. On startup the most recent files are replayed until the window is full.
/// </summary>
public sealed class JsonlAlarmHistoryStore(
    AlarmHistoryOptions options,
    TimeProvider? timeProvider = null) : IAlarmHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly List<AlarmEvent> _window = [];
    private readonly string _root = options.RootDirectory is { Length: > 0 } root
        ? root
        : Path.Combine(AppContext.BaseDirectory, "alarms");

    private StreamWriter? _writer;
    private string? _currentFilePath;

    public void Append(AlarmEvent alarmEvent)
    {
        ArgumentNullException.ThrowIfNull(alarmEvent);

        lock (_gate)
        {
            _window.Add(alarmEvent);
            while (_window.Count > Math.Max(1, options.MaxEntries))
            {
                _window.RemoveAt(0);
            }

            if (!options.Enabled)
            {
                return;
            }

            try
            {
                var now = _timeProvider.GetLocalNow();
                EnsureOpen_NoLock(now);
                _writer!.WriteLine(JsonSerializer.Serialize(alarmEvent, JsonOptions));
            }
            catch (IOException)
            {
                // Disk full / file locked: keep the in-memory event, reopen on the next append.
                Close_NoLock();
            }
            catch (JsonException)
            {
                // A non-serializable event must not break the engine; drop the file line only.
            }
        }
    }

    public IReadOnlyList<AlarmEvent> Query(AlarmHistoryQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        lock (_gate)
        {
            IEnumerable<AlarmEvent> events = _window;
            if (query.FromUtc is { } from)
            {
                events = events.Where(e => e.TimestampUtc >= from);
            }

            if (query.ToUtc is { } to)
            {
                events = events.Where(e => e.TimestampUtc <= to);
            }

            if (!string.IsNullOrWhiteSpace(query.AlarmId))
            {
                events = events.Where(e => string.Equals(e.AlarmId, query.AlarmId, StringComparison.OrdinalIgnoreCase));
            }

            if (query.EventKind is { } kind)
            {
                events = events.Where(e => e.EventKind == kind);
            }

            return events
                .OrderByDescending(e => e.TimestampUtc)
                .ThenByDescending(e => e.EventId)
                .Take(Math.Max(1, query.MaxCount))
                .ToArray();
        }
    }

    public IReadOnlyList<AlarmCountSummary> GetStatistics(int maxAlarms = 10)
    {
        lock (_gate)
        {
            return _window
                .Where(e => e.EventKind == AlarmEventKind.Triggered)
                .GroupBy(e => e.AlarmId, StringComparer.OrdinalIgnoreCase)
                .Select(g => new AlarmCountSummary(
                    g.Key,
                    g.Count(),
                    g.Min(e => e.TimestampUtc),
                    g.Max(e => e.TimestampUtc)))
                .OrderByDescending(s => s.Count)
                .ThenBy(s => s.AlarmId, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Max(1, maxAlarms))
                .ToArray();
        }
    }

    private void EnsureOpen_NoLock(DateTimeOffset now)
    {
        var fileName = FileName(DateOnly.FromDateTime(now.LocalDateTime));
        if (_writer is not null && _currentFilePath is not null)
        {
            if (Path.GetFileName(_currentFilePath) == fileName)
            {
                return;
            }

            Close_NoLock();
            SweepRetention_NoLock(now);
        }

        System.IO.Directory.CreateDirectory(_root);
        _currentFilePath = Path.Combine(_root, fileName);
        _writer = new StreamWriter(
            // FileShare.ReadWrite: the JSONL can be inspected while the station runs.
            new FileStream(_currentFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            AutoFlush = true
        };
    }

    private void Close_NoLock()
    {
        _writer?.Dispose();
        _writer = null;
        _currentFilePath = null;
    }

    private void SweepRetention_NoLock(DateTimeOffset now)
    {
        if (options.RetentionDays <= 0)
        {
            return;
        }

        try
        {
            var oldestAllowed = DateOnly.FromDateTime(now.LocalDateTime.Date.AddDays(-options.RetentionDays));
            foreach (var file in System.IO.Directory.EnumerateFiles(_root, "alarm-history-*.jsonl"))
            {
                if (TryParseDate(Path.GetFileName(file), out var fileDate) && fileDate < oldestAllowed)
                {
                    File.Delete(file);
                }
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup; never fail a history append for it.
        }
    }

    /// <summary>Replays the most recent history files (newest lines first) until the window is full.</summary>
    public void LoadRecentHistory()
    {
        lock (_gate)
        {
            if (!System.IO.Directory.Exists(_root))
            {
                return;
            }

            var capacity = Math.Max(1, options.MaxEntries);
            var collected = new List<AlarmEvent>(capacity);
            foreach (var file in System.IO.Directory.EnumerateFiles(_root, "alarm-history-*.jsonl")
                .OrderByDescending(f => f))
            {
                if (collected.Count >= capacity)
                {
                    break;
                }

                try
                {
                    var lines = ReadAllLinesShared(file)
                        .Where(line => !string.IsNullOrWhiteSpace(line))
                        .ToList();
                    // Newest line first; the window truncates at the old end, never the new end.
                    for (var i = lines.Count - 1; i >= 0 && collected.Count < capacity; i--)
                    {
                        if (JsonSerializer.Deserialize<AlarmEvent>(lines[i], JsonOptions) is { } alarmEvent)
                        {
                            collected.Add(alarmEvent);
                        }
                    }
                }
                catch (IOException)
                {
                    // Unreadable file: skip it, keep whatever was replayed so far.
                }
                catch (JsonException)
                {
                    // A torn line (crash mid-write) is expected; keep whatever was replayed so far.
                }
            }

            collected.Reverse();
            _window.Clear();
            _window.AddRange(collected);
        }
    }

    private static string FileName(DateOnly day) => $"alarm-history-{day:yyyyMMdd}.jsonl";

    /// <summary>Reads lines while another handle may still append (share read + write).</summary>
    private static IEnumerable<string> ReadAllLinesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            yield return line;
        }
    }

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
}
