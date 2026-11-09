namespace Station.Observability;

/// <summary>
/// File log options, bound from the <c>StationLog</c> config section.
/// </summary>
public sealed class StationLogOptions
{
    public const string SectionName = "StationLog";

    /// <summary>Master switch. When false no log files are written at all.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Log directory. Absolute, or relative to <c>AppContext.BaseDirectory</c>.
    /// Default: <c>{AppContext.BaseDirectory}/logs</c>.
    /// </summary>
    public string? LogDirectory { get; set; }

    /// <summary>File name prefix; files are <c>{prefix}-yyyyMMdd.log</c> (one per local day).</summary>
    public string FilePrefix { get; set; } = "station";

    /// <summary>
    /// Delete log files older than N days when rolling to a new day. 0 or negative disables cleanup.
    /// </summary>
    public int RetentionDays { get; set; } = 14;
}
