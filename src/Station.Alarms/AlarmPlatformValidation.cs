using Microsoft.Extensions.Configuration;

namespace Station.Alarms;

/// <summary>
/// Startup validation for the <c>Alarms</c> config section: rule-level checks (required fields,
/// enum values, threshold bounds, duplicate AlarmId) plus the Alarm → Tag cross reference
/// against <c>Tags:Entries</c>. Tag ids are read straight from configuration (no Device.Tags
/// dependency). Returns every error at once.
/// </summary>
public static class AlarmPlatformValidation
{
    public static IReadOnlyList<string> Validate(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var errors = new List<string>();

        var alarms = configuration
            .GetSection(AlarmPlatformOptions.SectionName)
            .Get<AlarmPlatformOptions>() ?? new AlarmPlatformOptions();
        var seenAlarmIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in alarms.Entries)
        {
            try
            {
                _ = entry.ToDefinition();
            }
            catch (InvalidOperationException ex)
            {
                errors.Add(ex.Message);
            }

            var alarmId = entry.AlarmId?.Trim();
            if (!string.IsNullOrWhiteSpace(alarmId) && !seenAlarmIds.Add(alarmId))
            {
                errors.Add($"Alarms:Entries duplicate AlarmId '{alarmId}'.");
            }
        }

        var tagIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in configuration.GetSection("Tags:Entries").GetChildren())
        {
            var tagId = child["TagId"]?.Trim();
            if (!string.IsNullOrWhiteSpace(tagId))
            {
                tagIds.Add(tagId);
            }
        }

        foreach (var entry in alarms.Entries)
        {
            var alarmId = entry.AlarmId?.Trim();
            var tagId = entry.SourceTagId?.Trim();
            if (!string.IsNullOrWhiteSpace(alarmId)
                && !string.IsNullOrWhiteSpace(tagId)
                && !tagIds.Contains(tagId))
            {
                errors.Add(
                    $"Alarms:Entries '{alarmId}' references unknown SourceTagId '{tagId}' (not in Tags:Entries).");
            }
        }

        return errors;
    }
}
