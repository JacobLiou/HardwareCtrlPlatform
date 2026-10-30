using Device.Contracts.Tags;

namespace Station.Alarms;

public enum AlarmKind
{
    /// <summary>Threshold on the tag's numeric value (requires Good quality).</summary>
    Threshold = 0,

    /// <summary>Triggers whenever the tag quality is not Good (Bad / Stale / Unknown).</summary>
    Quality = 1
}

public enum AlarmComparator
{
    /// <summary>value > High</summary>
    Above = 0,

    /// <summary>value < Low</summary>
    Below = 1,

    /// <summary>value < Low or value > High ([Low, High] is the normal band).</summary>
    Outside = 2
}

public enum AlarmSeverity
{
    Warning = 0,
    Error = 1
}

/// <summary>
/// One alarm rule bound to a source tag. Threshold rules only evaluate Good-quality numeric
/// samples; quality rules evaluate every snapshot.
/// </summary>
public sealed class AlarmDefinition
{
    public required string AlarmId { get; init; }

    public required string SourceTagId { get; init; }

    public AlarmKind Kind { get; init; } = AlarmKind.Quality;

    public AlarmComparator Comparator { get; init; } = AlarmComparator.Above;

    public double? Low { get; init; }

    public double? High { get; init; }

    public AlarmSeverity Severity { get; init; } = AlarmSeverity.Warning;

    public string Message { get; init; } = "";

    /// <summary>True (default): alarm stays active after the condition clears until acknowledged.</summary>
    public bool Latching { get; init; } = true;

    /// <summary>True (default): active alarm rejects workflow Start via NoActiveAlarmsInterlock.</summary>
    public bool BlocksStart { get; init; } = true;

    /// <param name="triggerText">What tripped it (value or quality), for the active alarm record.</summary>
    internal bool Matches(TagSnapshot snapshot, out string triggerText)
    {
        if (Kind == AlarmKind.Quality)
        {
            triggerText = $"quality={snapshot.Quality}";
            return snapshot.Quality != TagQuality.Good;
        }

        triggerText = $"value={snapshot.Value}";
        if (snapshot.Quality != TagQuality.Good || !TryToDouble(snapshot.Value, out var value))
        {
            return false;
        }

        return Comparator switch
        {
            AlarmComparator.Above => value > High,
            AlarmComparator.Below => value < Low,
            AlarmComparator.Outside => value < Low || value > High,
            _ => false
        };
    }

    private static bool TryToDouble(object? value, out double result)
    {
        switch (value)
        {
            case double d:
                result = d;
                return true;
            case int i:
                result = i;
                return true;
            case string s:
                return double.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out result);
            default:
                result = 0;
                return false;
        }
    }
}
