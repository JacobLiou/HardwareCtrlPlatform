using Device.Tags;
using Microsoft.Extensions.Configuration;

namespace Device.Hosting;

/// <summary>
/// Startup validation for the <c>Devices</c> + <c>Tags</c> config sections: required fields,
/// duplicate ids, and the Tag → Device cross reference. Returns every error at once so the
/// field can fix the whole file in one round. BCL-only string checks — capability / operation
/// level checks stay in the registry at first resolution.
/// </summary>
public static class DevicePlatformValidation
{
    public static IReadOnlyList<string> Validate(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var errors = new List<string>();

        var devices = configuration
            .GetSection(DevicePlatformOptions.SectionName)
            .Get<DevicePlatformOptions>() ?? new DevicePlatformOptions();
        var deviceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in devices.Entries)
        {
            try
            {
                _ = entry.ToDefinition();
            }
            catch (InvalidOperationException ex)
            {
                errors.Add(ex.Message);
            }

            var deviceId = entry.DeviceId?.Trim();
            if (!string.IsNullOrWhiteSpace(deviceId) && !deviceIds.Add(deviceId))
            {
                errors.Add($"Devices:Entries duplicate DeviceId '{deviceId}'.");
            }
        }

        var tags = configuration
            .GetSection(TagPlatformOptions.SectionName)
            .Get<TagPlatformOptions>() ?? new TagPlatformOptions();
        var tagIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in tags.Entries)
        {
            try
            {
                _ = entry.ToDefinition(tags.DefaultPeriodMs, resolveDeviceType: null);
            }
            catch (InvalidOperationException ex)
            {
                errors.Add(ex.Message);
            }

            var tagId = entry.TagId?.Trim();
            if (!string.IsNullOrWhiteSpace(tagId) && !tagIds.Add(tagId))
            {
                errors.Add($"Tags:Entries duplicate TagId '{tagId}'.");
            }

            var deviceId = entry.DeviceId?.Trim();
            if (!string.IsNullOrWhiteSpace(tagId)
                && !string.IsNullOrWhiteSpace(deviceId)
                && !deviceIds.Contains(deviceId))
            {
                errors.Add(
                    $"Tags:Entries '{tagId}' references unknown DeviceId '{deviceId}' (not in Devices:Entries).");
            }
        }

        return errors;
    }
}
