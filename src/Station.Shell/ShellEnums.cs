namespace Station.Shell;

/// <summary>Canonical status palette shared by StatusLight, AlarmBanner and app views.</summary>
public enum ShellStatus
{
    /// <summary>Idle / unknown / pending.</summary>
    Neutral = 0,

    /// <summary>Active / in progress (pulsing).</summary>
    Running = 1,

    /// <summary>Passed / healthy / good quality.</summary>
    Good = 2,

    /// <summary>Warning / stale / aborted.</summary>
    Warning = 3,

    /// <summary>Fault / failed / bad quality.</summary>
    Bad = 4
}

/// <summary>Severity for <see cref="AlarmBanner"/>.</summary>
public enum AlarmSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2
}
