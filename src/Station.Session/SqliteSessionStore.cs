using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace Station.Session;

/// <summary>
/// SQLite-backed session store (P13): one <c>Sessions</c> table — scalar columns for history
/// queries plus JSON columns for the step / measurement payload. Uploaded state is a column
/// (<c>UploadedAtUtc</c> NULL = pending) instead of a file move. Implements the same
/// <see cref="ISessionStore"/> + <see cref="ISessionHistoryStore"/> surfaces as
/// <see cref="JsonSessionStore"/>; all operations are serialized on one connection.
/// Timestamps are stored UTC round-trip ("O") so SQL ordering stays chronological.
/// </summary>
public sealed class SqliteSessionStore : ISessionStore, ISessionHistoryStore, IDisposable
{
    private const string Columns =
        "SessionId, StationId, OperatorId, RecipeName, RecipeVersion, StartedAtUtc, CompletedAtUtc, " +
        "Result, FaultReason, StepCount, StepsJson, MeasurementsJson, UploadedAtUtc, CreatedAtUtc";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SqliteConnection _connection;
    private readonly string _databasePath;

    public SqliteSessionStore(IOptions<SessionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _databasePath = ResolveDatabasePath(options.Value.DatabasePath);
        var directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = _databasePath, Pooling = false }.ToString());
        _connection.Open();

        Execute("CREATE TABLE IF NOT EXISTS Sessions (" +
                "SessionId TEXT PRIMARY KEY, " +
                "StationId TEXT NOT NULL, " +
                "OperatorId TEXT NULL, " +
                "RecipeName TEXT NULL, " +
                "RecipeVersion TEXT NULL, " +
                "StartedAtUtc TEXT NOT NULL, " +
                "CompletedAtUtc TEXT NOT NULL, " +
                "Result TEXT NOT NULL, " +
                "FaultReason TEXT NULL, " +
                "StepCount INTEGER NOT NULL, " +
                "StepsJson TEXT NOT NULL, " +
                "MeasurementsJson TEXT NULL, " +
                "UploadedAtUtc TEXT NULL, " +
                "CreatedAtUtc TEXT NOT NULL)");
        Execute("CREATE INDEX IF NOT EXISTS IX_Sessions_UploadedAtUtc ON Sessions (UploadedAtUtc)");
    }

    /// <summary>Absolute path of the database file backing this store.</summary>
    public string DatabasePath => _databasePath;

    public async Task<string> SaveAsync(SessionRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        cancellationToken.ThrowIfCancellationRequested();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = $"INSERT OR REPLACE INTO Sessions ({Columns}) VALUES " +
                "(@SessionId, @StationId, @OperatorId, @RecipeName, @RecipeVersion, @StartedAtUtc, @CompletedAtUtc, " +
                "@Result, @FaultReason, @StepCount, @StepsJson, @MeasurementsJson, NULL, @CreatedAtUtc)";
            Fill(command, record, createdAtUtc: DateTimeOffset.UtcNow);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return _databasePath;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> TryMarkUploadedAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText =
                "UPDATE Sessions SET UploadedAtUtc = @UploadedAtUtc WHERE SessionId = @SessionId AND UploadedAtUtc IS NULL";
            command.Parameters.AddWithValue("@UploadedAtUtc", FormatUtc(DateTimeOffset.UtcNow));
            command.Parameters.AddWithValue("@SessionId", sessionId.ToString());
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<PendingSession>> ListPendingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = $"SELECT SessionId, CreatedAtUtc FROM Sessions WHERE UploadedAtUtc IS NULL ORDER BY CreatedAtUtc";
            using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            var pending = new List<PendingSession>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pending.Add(new PendingSession(Guid.Parse(reader.GetString(0)), _databasePath));
            }

            return pending;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> TryReadPendingAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var record = await QuerySingleAsync(
                $"SELECT {Columns} FROM Sessions WHERE SessionId = @SessionId AND UploadedAtUtc IS NULL",
                sessionId, cancellationToken).ConfigureAwait(false);
            return record is null ? null : JsonSerializer.Serialize(record, JsonOptions);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<SessionSummary>> ListAsync(SessionHistoryQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var maxCount = Math.Max(0, query.MaxCount);
        if (maxCount == 0)
        {
            return Array.Empty<SessionSummary>();
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = $"SELECT {Columns} FROM Sessions ORDER BY StartedAtUtc DESC LIMIT @Limit";
            command.Parameters.AddWithValue("@Limit", maxCount);
            using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            var summaries = new List<SessionSummary>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                summaries.Add(MapSummary(reader));
            }

            return summaries;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SessionRecord?> TryGetAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await QuerySingleAsync(
                $"SELECT {Columns} FROM Sessions WHERE SessionId = @SessionId", sessionId, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Imports legacy pending JSON session files (Json store layout) that are not yet in the
    /// database. Corrupt files are skipped; already-stored SessionIds are not overwritten, so
    /// repeated imports are idempotent. Returns the number of newly imported sessions.
    /// </summary>
    public async Task<int> ImportPendingJsonAsync(string directory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        var imported = 0;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();

            SessionRecord? record;
            try
            {
                record = JsonSerializer.Deserialize<SessionRecord>(await File.ReadAllTextAsync(path, cancellationToken)
                    .ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                continue; // corrupt / unreadable legacy file — must not block the import
            }

            if (record is null)
            {
                continue;
            }

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using var command = _connection.CreateCommand();
                command.CommandText = $"INSERT OR IGNORE INTO Sessions ({Columns}) VALUES " +
                    "(@SessionId, @StationId, @OperatorId, @RecipeName, @RecipeVersion, @StartedAtUtc, @CompletedAtUtc, " +
                    "@Result, @FaultReason, @StepCount, @StepsJson, @MeasurementsJson, NULL, @CreatedAtUtc)";
                Fill(command, record, createdAtUtc: File.GetCreationTimeUtc(path));
                if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0)
                {
                    imported++;
                }
            }
            finally
            {
                _gate.Release();
            }
        }

        return imported;
    }

    private async Task<SessionRecord?> QuerySingleAsync(string sql, Guid sessionId, CancellationToken cancellationToken)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@SessionId", sessionId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var stepsJson = reader.GetString(10);
        var steps = JsonSerializer.Deserialize<List<SessionStepRecord>>(stepsJson) ?? new List<SessionStepRecord>();
        var measurementsJson = GetStringOrNull(reader, 11);
        var measurements = measurementsJson is null
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, object?>>(measurementsJson);

        return new SessionRecord(
            Guid.Parse(reader.GetString(0)),
            reader.GetString(1),
            GetStringOrNull(reader, 2),
            GetStringOrNull(reader, 3),
            GetStringOrNull(reader, 4),
            ParseUtc(reader.GetString(5)),
            ParseUtc(reader.GetString(6)),
            reader.GetString(7),
            GetStringOrNull(reader, 8),
            steps,
            measurements);
    }

    private SessionSummary MapSummary(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)),
        reader.GetString(1),
        GetStringOrNull(reader, 2),
        GetStringOrNull(reader, 3),
        GetStringOrNull(reader, 4),
        ParseUtc(reader.GetString(5)),
        ParseUtc(reader.GetString(6)),
        reader.GetString(7),
        GetStringOrNull(reader, 8),
        reader.GetInt32(9),
        reader.IsDBNull(12) ? SessionFileState.Pending : SessionFileState.Uploaded,
        _databasePath);

    private void Execute(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Fill(SqliteCommand command, SessionRecord record, DateTimeOffset createdAtUtc)
    {
        command.Parameters.AddWithValue("@SessionId", record.SessionId.ToString());
        command.Parameters.AddWithValue("@StationId", record.StationId);
        command.Parameters.AddWithValue("@OperatorId", (object?)record.OperatorId ?? DBNull.Value);
        command.Parameters.AddWithValue("@RecipeName", (object?)record.RecipeName ?? DBNull.Value);
        command.Parameters.AddWithValue("@RecipeVersion", (object?)record.RecipeVersion ?? DBNull.Value);
        command.Parameters.AddWithValue("@StartedAtUtc", FormatUtc(record.StartedAtUtc));
        command.Parameters.AddWithValue("@CompletedAtUtc", FormatUtc(record.CompletedAtUtc));
        command.Parameters.AddWithValue("@Result", record.Result);
        command.Parameters.AddWithValue("@FaultReason", (object?)record.FaultReason ?? DBNull.Value);
        command.Parameters.AddWithValue("@StepCount", record.Steps.Count);
        command.Parameters.AddWithValue("@StepsJson", JsonSerializer.Serialize(record.Steps));
        command.Parameters.AddWithValue("@MeasurementsJson",
            record.Measurements is null ? DBNull.Value : JsonSerializer.Serialize(record.Measurements));
        command.Parameters.AddWithValue("@CreatedAtUtc", FormatUtc(createdAtUtc));
    }

    private static string? GetStringOrNull(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseUtc(string value) =>
        DateTimeOffset.ParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static string ResolveDatabasePath(string? configured) =>
        string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(AppContext.BaseDirectory, "sessions.db")
            : Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(AppContext.BaseDirectory, configured);

    /// <summary>Closes the database connection (called by the DI container on host shutdown).</summary>
    public void Dispose()
    {
        _connection.Dispose();
        _gate.Dispose();
    }
}
