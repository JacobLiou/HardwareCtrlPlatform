namespace Station.Alarms;

/// <summary>Alarm rule set, bound from the <c>Alarms</c> config section. Validated at startup (fail-fast).</summary>
public sealed class AlarmPlatformOptions
{
    public const string SectionName = "Alarms";

    public List<AlarmRuleOptions> Entries { get; set; } = [];

    /// <summary>History persistence + shelving UI backing (bound from <c>Alarms:History</c>).</summary>
    public AlarmHistoryOptions History { get; set; } = new();

    public IReadOnlyList<AlarmDefinition> ToDefinitions()
    {
        var definitions = new List<AlarmDefinition>(Entries.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in Entries)
        {
            var definition = entry.ToDefinition();
            if (!seen.Add(definition.AlarmId))
            {
                throw new InvalidOperationException($"Alarms:Entries duplicate AlarmId '{definition.AlarmId}'.");
            }

            definitions.Add(definition);
        }

        return definitions;
    }
}

public sealed class AlarmRuleOptions
{
    public string AlarmId { get; set; } = "";

    public string SourceTagId { get; set; } = "";

    /// <summary>Threshold | Quality (default Quality).</summary>
    public string Kind { get; set; } = nameof(AlarmKind.Quality);

    /// <summary>Above | Below | Outside (threshold only; default Above).</summary>
    public string Comparator { get; set; } = nameof(AlarmComparator.Above);

    public double? Low { get; set; }

    public double? High { get; set; }

    /// <summary>Warning | Error (default Warning).</summary>
    public string Severity { get; set; } = nameof(AlarmSeverity.Warning);

    public string? Message { get; set; }

    public bool Latching { get; set; } = true;

    public bool BlocksStart { get; set; } = true;

    internal AlarmDefinition ToDefinition()
    {
        if (string.IsNullOrWhiteSpace(AlarmId))
        {
            throw new InvalidOperationException("Alarms:Entries AlarmId is required.");
        }

        if (string.IsNullOrWhiteSpace(SourceTagId))
        {
            throw new InvalidOperationException($"Alarms:Entries SourceTagId is required for '{AlarmId}'.");
        }

        if (!TryParseEnum<AlarmKind>(Kind, out var kind))
        {
            throw new InvalidOperationException($"Alarms:Entries '{AlarmId}' has invalid Kind '{Kind}' (Threshold|Quality).");
        }

        if (!TryParseEnum<AlarmComparator>(Comparator, out var comparator))
        {
            throw new InvalidOperationException($"Alarms:Entries '{AlarmId}' has invalid Comparator '{Comparator}' (Above|Below|Outside).");
        }

        if (!TryParseEnum<AlarmSeverity>(Severity, out var severity))
        {
            throw new InvalidOperationException($"Alarms:Entries '{AlarmId}' has invalid Severity '{Severity}' (Warning|Error).");
        }

        if (kind == AlarmKind.Threshold)
        {
            var needsLow = comparator is AlarmComparator.Below or AlarmComparator.Outside;
            var needsHigh = comparator is AlarmComparator.Above or AlarmComparator.Outside;
            if (needsLow && Low is null)
            {
                throw new InvalidOperationException($"Alarms:Entries '{AlarmId}' ({comparator}) requires Low.");
            }

            if (needsHigh && High is null)
            {
                throw new InvalidOperationException($"Alarms:Entries '{AlarmId}' ({comparator}) requires High.");
            }
        }

        return new AlarmDefinition
        {
            AlarmId = AlarmId,
            SourceTagId = SourceTagId,
            Kind = kind,
            Comparator = comparator,
            Low = Low,
            High = High,
            Severity = severity,
            Message = Message ?? "",
            Latching = Latching,
            BlocksStart = BlocksStart
        };
    }

    private static bool TryParseEnum<T>(string text, out T value)
        where T : struct, Enum
    {
        value = default;
        return string.IsNullOrWhiteSpace(text) || Enum.TryParse(text, ignoreCase: false, out value);
    }
}
