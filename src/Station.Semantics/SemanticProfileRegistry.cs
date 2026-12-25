using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Semantics;

public sealed class SemanticProfileRegistry
{
    private readonly Dictionary<string, SemanticProfileDefinition> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SemanticDriverMapping> _drivers = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<SemanticProfileDefinition> Profiles => _profiles.Values.ToArray();
    public IReadOnlyCollection<SemanticDriverMapping> Drivers => _drivers.Values.ToArray();

    public void Register(SemanticProfileDefinition profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var key = Key(profile.ProfileId, profile.Version);
        if (!_profiles.TryAdd(key, profile))
        {
            throw new InvalidOperationException($"Semantic Profile '{key}' is already registered.");
        }
    }

    public void RegisterDriver(SemanticDriverMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        var profile = GetProfile(mapping.ProfileId, mapping.ProfileVersion)
            ?? throw new InvalidOperationException($"Semantic Profile '{mapping.ProfileId}@{mapping.ProfileVersion}' is not registered.");
        var key = Key(mapping.DriverId, mapping.DriverVersion);
        if (!_drivers.TryAdd(key, mapping))
        {
            throw new InvalidOperationException($"Semantic Driver mapping '{key}' is already registered.");
        }
    }

    public SemanticProfileDefinition? GetProfile(string profileId, string version) =>
        _profiles.TryGetValue(Key(profileId, version), out var profile) ? profile : null;

    public SemanticDriverMapping? GetDriverMapping(string driverId, string version) =>
        _drivers.TryGetValue(Key(driverId, version), out var mapping) ? mapping : null;

    public SemanticBundleValidationResult ValidateBundle(
        StationBundle bundle,
        Func<string, string, DriverCapabilityDocument?> resolveDriver)
    {
        var reports = new List<SemanticCompatibilityReport>();
        var errors = new List<string>();
        var warnings = new List<string>();
        foreach (var alias in bundle.AliasBindings)
        {
            if (string.IsNullOrWhiteSpace(alias.SemanticProfile))
            {
                warnings.Add($"Alias '{alias.Alias}' has no SemanticProfile; replacement compatibility is not guaranteed.");
                continue;
            }

            var reference = ParseReference(alias.SemanticProfile);
            var instance = bundle.Instances.FirstOrDefault(item => item.InstanceId == alias.DeviceInstanceId);
            if (instance is null)
            {
                errors.Add($"Alias '{alias.Alias}' references unknown instance '{alias.DeviceInstanceId}'.");
                continue;
            }

            var profile = GetProfile(reference.Id, reference.Version);
            if (profile is null)
            {
                errors.Add($"Alias '{alias.Alias}' references unknown SemanticProfile '{alias.SemanticProfile}'.");
                continue;
            }

            var mapping = GetDriverMapping(instance.DriverId, instance.DriverVersion);
            if (mapping is null)
            {
                errors.Add($"Driver '{instance.DriverId}@{instance.DriverVersion}' has no mapping for '{alias.SemanticProfile}'.");
                continue;
            }

            var contract = resolveDriver(instance.DriverId, instance.DriverVersion);
            if (contract is null)
            {
                errors.Add($"Driver contract '{instance.DriverId}@{instance.DriverVersion}' was not found.");
                continue;
            }

            var report = SemanticCompatibilityEvaluator.Evaluate(profile, mapping, contract);
            reports.Add(report);
            errors.AddRange(report.Errors.Select(error => $"Alias '{alias.Alias}': {error}"));
            warnings.AddRange(report.Warnings.Select(warning => $"Alias '{alias.Alias}': {warning}"));
        }

        return new SemanticBundleValidationResult(reports, errors.Distinct().ToArray(), warnings.Distinct().ToArray());
    }

    public static (string Id, string Version) ParseReference(string reference)
    {
        var parts = reference.Split('@', 2, StringSplitOptions.TrimEntries);
        return parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[0]) && !string.IsNullOrWhiteSpace(parts[1])
            ? (parts[0], parts[1])
            : throw new InvalidOperationException($"Semantic Profile reference '{reference}' must be 'profileId@version'.");
    }

    private static string Key(string first, string second) => $"{first}@{second}";
}
