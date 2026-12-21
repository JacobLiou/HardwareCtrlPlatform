namespace Station.Session;

/// <summary>Where a stored session file currently lives (waiting for upload vs already uploaded).</summary>
public enum SessionFileState
{
    Pending = 0,

    Uploaded = 1
}

/// <summary>History query for <see cref="ISessionHistoryStore.ListAsync"/> (pending + uploaded merged, newest first).</summary>
public sealed record SessionHistoryQuery
{
    /// <summary>Maximum rows to return. Default 100.</summary>
    public int MaxCount { get; init; } = 100;
}

/// <summary>One row of session history (P12): summary projection of a stored <see cref="SessionRecord"/>.</summary>
public sealed record SessionSummary(
    Guid SessionId,
    string StationId,
    string? OperatorId,
    string? RecipeName,
    string? RecipeVersion,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    string Result,
    string? FaultReason,
    int StepCount,
    SessionFileState FileState,
    string FilePath)
{
    public TimeSpan Duration => CompletedAtUtc - StartedAtUtc;
}

/// <summary>
/// Read-only history surface for the Session History tab (P12 field look-back).
/// Lists pending + uploaded records merged, newest first; does not take part in the save / upload pipeline.
/// </summary>
public interface ISessionHistoryStore
{
    /// <summary>Session summaries, newest first. Corrupt files are skipped, never thrown.</summary>
    Task<IReadOnlyList<SessionSummary>> ListAsync(SessionHistoryQuery query, CancellationToken cancellationToken = default);

    /// <summary>Full record by id (pending or uploaded); null when unknown or unreadable.</summary>
    Task<SessionRecord?> TryGetAsync(Guid sessionId, CancellationToken cancellationToken = default);
}
