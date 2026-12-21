using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Station.Session;

/// <summary>Session persistence options (bound from the <c>Session</c> config section).</summary>
public sealed class SessionOptions
{
    /// <summary>
    /// Storage provider: <c>Json</c> (default, human-inspectable files) or <c>Sqlite</c>
    /// (single <c>sessions.db</c>, recommended for real stations). Unknown values fail fast
    /// in <c>AddStationSession</c>.
    /// </summary>
    public string? Store { get; set; }

    /// <summary>SQLite database file (Sqlite store only). Default <c>{AppContext.BaseDirectory}/sessions.db</c>; relative paths resolve against it.</summary>
    public string? DatabasePath { get; set; }

    /// <summary>
    /// Optional legacy pending-JSON directory (Json store layout) imported once into the SQLite
    /// store at startup (Sqlite only). Idempotent; files are only read, never moved or deleted.
    /// </summary>
    public string? ImportPendingJsonFrom { get; set; }

    public string StationId { get; set; } = "STATION";

    public string? OperatorId { get; set; }

    public string? RecipeName { get; set; }

    public string? RecipeVersion { get; set; }

    /// <summary>Root directory for session files. Default: <c>{AppContext.BaseDirectory}/sessions</c>.</summary>
    public string? RootDirectory { get; set; }
}

/// <summary>One pending session file discovered by <see cref="ISessionStore.ListPendingAsync"/>.</summary>
public sealed record PendingSession(Guid SessionId, string FilePath);

/// <summary>Local-first session file store. Save → pending; upload ack → uploaded.</summary>
public interface ISessionStore
{
    /// <summary>Writes the record into <c>pending</c> atomically. Returns the file path.</summary>
    Task<string> SaveAsync(SessionRecord record, CancellationToken cancellationToken = default);

    /// <summary>Moves a pending session to <c>uploaded</c>. Returns false when no pending file matches.</summary>
    Task<bool> TryMarkUploadedAsync(Guid sessionId, CancellationToken cancellationToken = default);

    /// <summary>Pending sessions (oldest first).</summary>
    Task<IReadOnlyList<PendingSession>> ListPendingAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads the pending session JSON text; null when not pending (missing / already uploaded).</summary>
    Task<string?> TryReadPendingAsync(Guid sessionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// JSON file store: <c>{root}/pending/{sessionId}.json</c> → <c>{root}/uploaded/{sessionId}.json</c>.
/// Writes are atomic (temp file + move) so a crash never leaves a half-written session.
/// Also implements the read-only <see cref="ISessionHistoryStore"/> surface (pending + uploaded merged).
/// </summary>
public sealed class JsonSessionStore(IOptions<SessionOptions> options) : ISessionStore, ISessionHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _root = options.Value.RootDirectory is { Length: > 0 } root
        ? root
        : Path.Combine(AppContext.BaseDirectory, "sessions");

    private string PendingDirectory => Path.Combine(_root, "pending");

    private string UploadedDirectory => Path.Combine(_root, "uploaded");

    public async Task<string> SaveAsync(SessionRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(PendingDirectory);

        var target = Path.Combine(PendingDirectory, $"{record.SessionId}.json");
        var temp = Path.Combine(PendingDirectory, $".{record.SessionId}.tmp");

        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, record, JsonOptions, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, target, overwrite: true);
        return target;
    }

    public Task<bool> TryMarkUploadedAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var source = Path.Combine(PendingDirectory, $"{sessionId}.json");
        if (!File.Exists(source))
        {
            return Task.FromResult(false);
        }

        Directory.CreateDirectory(UploadedDirectory);
        File.Move(source, Path.Combine(UploadedDirectory, $"{sessionId}.json"), overwrite: true);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<PendingSession>> ListPendingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(PendingDirectory))
        {
            return Task.FromResult<IReadOnlyList<PendingSession>>(Array.Empty<PendingSession>());
        }

        var pending = Directory.EnumerateFiles(PendingDirectory, "*.json")
            .Where(path => Guid.TryParse(Path.GetFileNameWithoutExtension(path), out _))
            .Select(path => new PendingSession(
                Guid.Parse(Path.GetFileNameWithoutExtension(path)),
                path))
            .OrderBy(item => File.GetCreationTimeUtc(item.FilePath))
            .ToList();
        return Task.FromResult<IReadOnlyList<PendingSession>>(pending);
    }

    public async Task<string?> TryReadPendingAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var source = Path.Combine(PendingDirectory, $"{sessionId}.json");
        if (!File.Exists(source))
        {
            return null;
        }

        return await File.ReadAllTextAsync(source, cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<SessionSummary>> ListAsync(SessionHistoryQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(_root))
        {
            return Task.FromResult<IReadOnlyList<SessionSummary>>(Array.Empty<SessionSummary>());
        }

        var summaries = new List<SessionSummary>();
        CollectSummaries(PendingDirectory, SessionFileState.Pending, summaries);
        CollectSummaries(UploadedDirectory, SessionFileState.Uploaded, summaries);

        var ordered = summaries
            .OrderByDescending(summary => summary.StartedAtUtc)
            .Take(Math.Max(0, query.MaxCount))
            .ToList();
        return Task.FromResult<IReadOnlyList<SessionSummary>>(ordered);
    }

    public Task<SessionRecord?> TryGetAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Uploaded first: after a move the pending file no longer exists, so both probes are cheap.
        var record = TryReadRecord(Path.Combine(UploadedDirectory, $"{sessionId}.json"))
            ?? TryReadRecord(Path.Combine(PendingDirectory, $"{sessionId}.json"));
        return Task.FromResult(record);
    }

    private void CollectSummaries(string directory, SessionFileState state, List<SessionSummary> summaries)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            // One corrupt / foreign file must not blank the whole history tab — skip it.
            var record = TryReadRecord(path);
            if (record is not null)
            {
                summaries.Add(ToSummary(record, state, path));
            }
        }
    }

    private static SessionRecord? TryReadRecord(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<SessionRecord>(stream, JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static SessionSummary ToSummary(SessionRecord record, SessionFileState state, string path) =>
        new(
            record.SessionId,
            record.StationId,
            record.OperatorId,
            record.RecipeName,
            record.RecipeVersion,
            record.StartedAtUtc,
            record.CompletedAtUtc,
            record.Result,
            record.FaultReason,
            record.Steps.Count,
            state,
            path);
}
