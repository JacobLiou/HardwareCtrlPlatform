using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Semantics;

public static class DeviceReplacementPlanner
{
    public static DeviceReplacementPlan Analyze(
        StationBundle bundle,
        string aliasName,
        string targetInstanceId,
        SemanticProfileRegistry registry,
        Func<string, string, DriverCapabilityDocument?> resolveDriver)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var alias = bundle.AliasBindings.FirstOrDefault(item => item.Alias == aliasName);
        if (alias is null)
        {
            errors.Add($"Device Alias '{aliasName}' was not found.");
            return Failure(aliasName, targetInstanceId, string.Empty, errors, warnings);
        }

        var target = bundle.Instances.FirstOrDefault(instance => instance.InstanceId == targetInstanceId);
        if (target is null)
        {
            errors.Add($"Target instance '{targetInstanceId}' was not found.");
        }

        var profileReference = alias.SemanticProfile;
        if (string.IsNullOrWhiteSpace(profileReference))
        {
            errors.Add($"Alias '{aliasName}' has no SemanticProfile and cannot prove replacement compatibility.");
        }

        SemanticProfileDefinition? profile = null;
        SemanticDriverMapping? mapping = null;
        DriverCapabilityDocument? contract = null;
        if (profileReference is not null)
        {
            try
            {
                var reference = SemanticProfileRegistry.ParseReference(profileReference);
                profile = registry.GetProfile(reference.Id, reference.Version);
                if (profile is null)
                {
                    errors.Add($"Semantic Profile '{profileReference}' was not found.");
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
        }

        if (target is not null)
        {
            mapping = registry.GetDriverMapping(target.DriverId, target.DriverVersion);
            if (mapping is null)
            {
                errors.Add($"Target driver '{target.DriverId}@{target.DriverVersion}' has no Semantic Profile mapping.");
            }

            contract = resolveDriver(target.DriverId, target.DriverVersion);
            if (contract is null)
            {
                errors.Add($"Target driver contract '{target.DriverId}@{target.DriverVersion}' was not found.");
            }
        }

        SemanticCompatibilityReport report;
        if (profile is not null && mapping is not null && contract is not null)
        {
            report = SemanticCompatibilityEvaluator.Evaluate(profile, mapping, contract);
            errors.AddRange(report.Errors);
            warnings.AddRange(report.Warnings);
        }
        else
        {
            report = new SemanticCompatibilityReport(
                profileReference ?? string.Empty,
                target?.DriverId ?? string.Empty,
                target?.DriverVersion ?? string.Empty,
                errors.ToArray(),
                warnings.ToArray(),
                []);
        }

        var updated = errors.Count == 0 && target is not null
            ? bundle with
            {
                Aliases = bundle.AliasBindings.Select(item => item.Alias == aliasName
                    ? item with { DeviceInstanceId = targetInstanceId }
                    : item).ToArray()
            }
            : null;
        var flowHash = FlowHash(bundle);
        return new DeviceReplacementPlan(
            aliasName,
            alias.DeviceInstanceId,
            targetInstanceId,
            profileReference ?? string.Empty,
            flowHash,
            updated is null ? string.Empty : FlowHash(updated),
            updated,
            report,
            errors.Distinct().ToArray(),
            warnings.Distinct().ToArray());
    }

    private static DeviceReplacementPlan Failure(
        string aliasName,
        string targetInstanceId,
        string profileReference,
        IReadOnlyList<string> errors,
        IReadOnlyList<string> warnings) => new(
        aliasName,
        string.Empty,
        targetInstanceId,
        profileReference,
        string.Empty,
        string.Empty,
        null,
        new SemanticCompatibilityReport(profileReference, string.Empty, string.Empty, errors, warnings, []),
        errors,
        warnings);

    private static string FlowHash(StationBundle bundle)
    {
        var json = JsonSerializer.Serialize(bundle.Flows, FlowJson.Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }
}
