using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Device.Plugin.Contracts;
using Station.Flow;
using Station.Flow.Contracts;
using Station.Semantics;
using Station.Security;

namespace Station.Bundle;

public sealed class StationBundleFileStore : IStationBundleStore
{
    private static readonly JsonSerializerOptions HistoryJsonOptions = new(FlowJson.Options) { WriteIndented = false };

    private readonly string _root;
    private readonly SemanticProfileRegistry? _semanticProfiles;
    private readonly IBundleTrustPolicy? _bundleTrust;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _stationLocks = new(StringComparer.OrdinalIgnoreCase);

    public StationBundleFileStore(
        string rootDirectory,
        SemanticProfileRegistry? semanticProfiles = null,
        IBundleTrustPolicy? bundleTrust = null)
    {
        _root = Path.GetFullPath(rootDirectory);
        _semanticProfiles = semanticProfiles;
        _bundleTrust = bundleTrust;
    }

    public async Task<StationBundlePublication> PublishAsync(
        StationBundle bundle,
        Func<string, string, DriverCapabilityDocument?> resolveDriver,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ValidateSegment(bundle.StationId, nameof(bundle.StationId));
        ValidateSegment(bundle.Version, nameof(bundle.Version));
        var gate = _stationLocks.GetOrAdd(bundle.StationId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bundleJson = JsonSerializer.Serialize(bundle, FlowJson.Options);
            var bundleHash = Hash(bundleJson);
            var versionDirectory = VersionDirectory(bundle.StationId, bundle.Version);
            var publicationPath = Path.Combine(versionDirectory, "publication.json");
            if (File.Exists(publicationPath))
            {
                var existing = await VerifyPublicationAsync(bundle.StationId, bundle.Version, cancellationToken).ConfigureAwait(false);
                if (existing.BundleSha256 == bundleHash)
                {
                    return existing;
                }

                throw new StationBundleVersionConflictException(bundle.StationId, bundle.Version);
            }

            var semantic = _semanticProfiles?.ValidateBundle(bundle, resolveDriver);
            if (semantic is { Compatible: false })
            {
                throw new StationBundleCompatibilityException(semantic.Errors);
            }

            var warnings = semantic?.Warnings ?? [];
            var plans = new FlowCompiler().CompileAll(bundle, resolveDriver);
            var planHashes = plans.ToDictionary(
                plan => $"{plan.FlowId}@{plan.FlowVersion}",
                plan => plan.PlanHash,
                StringComparer.OrdinalIgnoreCase);
            var created = !Directory.Exists(versionDirectory);
            try
            {
                Directory.CreateDirectory(versionDirectory);
                var bundlePath = Path.Combine(versionDirectory, "station-bundle.json");
                await WriteAtomicAsync(bundlePath, bundleJson, overwrite: false, cancellationToken).ConfigureAwait(false);
                foreach (var plan in plans)
                {
                    var planPath = Path.Combine(versionDirectory, PlanFileName(plan.FlowId, plan.FlowVersion));
                    await WriteAtomicAsync(planPath, JsonSerializer.Serialize(plan, FlowJson.Options), overwrite: false, cancellationToken).ConfigureAwait(false);
                }

                var publication = new StationBundlePublication(
                    bundle.StationId,
                    bundle.Version,
                    Path.GetRelativePath(_root, bundlePath),
                    bundleHash,
                    planHashes,
                    DateTimeOffset.UtcNow,
                    NormalizeActor(actor),
                    warnings);
                await WriteAtomicAsync(publicationPath, JsonSerializer.Serialize(publication, FlowJson.Options), overwrite: false, cancellationToken).ConfigureAwait(false);
                await AppendHistoryAsync(
                    bundle.StationId,
                    new StationBundleHistoryEntry(
                        DateTimeOffset.UtcNow,
                        StationBundleHistoryAction.Published,
                        bundle.StationId,
                        bundle.Version,
                        NormalizeActor(actor),
                        bundleHash),
                    cancellationToken).ConfigureAwait(false);
                return publication;
            }
            catch
            {
                if (created && Directory.Exists(versionDirectory))
                {
                    Directory.Delete(versionDirectory, recursive: true);
                }

                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<StationBundlePublication> ActivateAsync(
        string stationId,
        string version,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var gate = _stationLocks.GetOrAdd(stationId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var publication = await VerifyPublicationAsync(stationId, version, cancellationToken).ConfigureAwait(false);
            var active = new StationBundleActiveRelease(
                stationId,
                version,
                publication.BundleSha256,
                DateTimeOffset.UtcNow,
                NormalizeActor(actor));
            await WriteAtomicAsync(ActivePath(stationId), JsonSerializer.Serialize(active, FlowJson.Options), overwrite: true, cancellationToken).ConfigureAwait(false);
            await AppendHistoryAsync(
                stationId,
                new StationBundleHistoryEntry(
                    DateTimeOffset.UtcNow,
                    StationBundleHistoryAction.Activated,
                    stationId,
                    version,
                    NormalizeActor(actor),
                    publication.BundleSha256),
                cancellationToken).ConfigureAwait(false);
            return publication;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<StationBundlePublication> RollbackAsync(
        string stationId,
        string targetVersion,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var gate = _stationLocks.GetOrAdd(stationId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await GetActiveReleaseAsync(stationId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Station '{stationId}' has no active release to roll back from.");
            var target = await VerifyPublicationAsync(stationId, targetVersion, cancellationToken).ConfigureAwait(false);
            var active = new StationBundleActiveRelease(
                stationId,
                targetVersion,
                target.BundleSha256,
                DateTimeOffset.UtcNow,
                NormalizeActor(actor),
                current.Version);
            await WriteAtomicAsync(ActivePath(stationId), JsonSerializer.Serialize(active, FlowJson.Options), overwrite: true, cancellationToken).ConfigureAwait(false);
            await AppendHistoryAsync(
                stationId,
                new StationBundleHistoryEntry(
                    DateTimeOffset.UtcNow,
                    StationBundleHistoryAction.RolledBack,
                    stationId,
                    targetVersion,
                    NormalizeActor(actor),
                    target.BundleSha256,
                    current.Version),
                cancellationToken).ConfigureAwait(false);
            return target;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<StationBundle?> GetAsync(
        string stationId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var publication = await ReadPublicationAsync(stationId, version, cancellationToken).ConfigureAwait(false);
        var bundlePath = Path.Combine(VersionDirectory(stationId, version), "station-bundle.json");
        var json = await File.ReadAllTextAsync(bundlePath, cancellationToken).ConfigureAwait(false);
        if (Hash(json) != publication.BundleSha256)
        {
            throw new InvalidDataException($"Station Bundle '{stationId}@{version}' hash mismatch.");
        }

        var bundle = JsonSerializer.Deserialize<StationBundle>(json, FlowJson.Options)
            ?? throw new InvalidDataException("Station Bundle file is empty.");
        var errors = FlowContractValidator.ValidateBundle(bundle);
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join("; ", errors));
        }

        return bundle;
    }

    public async Task<StationBundle?> GetActiveAsync(
        string stationId,
        CancellationToken cancellationToken = default)
    {
        var active = await GetActiveReleaseAsync(stationId, cancellationToken).ConfigureAwait(false);
        return active is null ? null : await GetAsync(stationId, active.Version, cancellationToken).ConfigureAwait(false);
    }

    public async Task<StationBundleActiveRelease?> GetActiveReleaseAsync(
        string stationId,
        CancellationToken cancellationToken = default)
    {
        var path = ActivePath(stationId);
        if (!File.Exists(path))
        {
            return null;
        }

        var active = JsonSerializer.Deserialize<StationBundleActiveRelease>(
            await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false),
            FlowJson.Options);
        return active;
    }

    public async Task<StationBundleCompatibilityReport> GetCompatibilityReportAsync(
        string stationId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var publication = await VerifyPublicationAsync(stationId, version, cancellationToken).ConfigureAwait(false);
        var bundle = await GetAsync(stationId, version, cancellationToken).ConfigureAwait(false);
        return new StationBundleCompatibilityReport(
            stationId,
            version,
            publication.BundleSha256,
            bundle!.DriverPackages,
            publication.PlanHashes,
            [],
            publication.Warnings ?? []);
    }

    public async Task<ExecutionPlan?> GetExecutionPlanAsync(
        string stationId,
        string bundleVersion,
        string flowId,
        string flowVersion,
        CancellationToken cancellationToken = default)
    {
        var publication = await ReadPublicationAsync(stationId, bundleVersion, cancellationToken).ConfigureAwait(false);
        var key = $"{flowId}@{flowVersion}";
        if (!publication.PlanHashes.TryGetValue(key, out var expectedHash))
        {
            throw new FileNotFoundException($"ExecutionPlan '{key}' was not found in '{stationId}@{bundleVersion}'.");
        }

        var planPath = Path.Combine(VersionDirectory(stationId, bundleVersion), PlanFileName(flowId, flowVersion));
        var plan = JsonSerializer.Deserialize<ExecutionPlan>(
            await File.ReadAllTextAsync(planPath, cancellationToken).ConfigureAwait(false),
            FlowJson.Options) ?? throw new InvalidDataException("ExecutionPlan file is empty.");
        if (plan.PlanHash != expectedHash || ComputePlanHash(plan) != expectedHash)
        {
            throw new InvalidDataException($"ExecutionPlan '{key}' hash mismatch.");
        }

        return plan;
    }

    public async Task<IReadOnlyList<StationBundlePublication>> ListAsync(
        string stationId,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(StationDirectory(stationId), "versions");
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var publications = new List<StationBundlePublication>();
        foreach (var publicationPath in Directory.GetFiles(directory, "publication.json", SearchOption.AllDirectories))
        {
            var version = Path.GetFileName(Path.GetDirectoryName(publicationPath))!;
            publications.Add(await VerifyPublicationAsync(stationId, version, cancellationToken).ConfigureAwait(false));
        }

        return publications.OrderBy(publication => publication.PublishedAtUtc).ToArray();
    }

    public async Task<IReadOnlyList<StationBundleHistoryEntry>> ReadHistoryAsync(
        string stationId,
        CancellationToken cancellationToken = default)
    {
        var path = HistoryPath(stationId);
        if (!File.Exists(path))
        {
            return [];
        }

        var entries = new List<StationBundleHistoryEntry>();
        foreach (var line in await File.ReadAllLinesAsync(path, cancellationToken).ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                entries.Add(JsonSerializer.Deserialize<StationBundleHistoryEntry>(line, FlowJson.Options)
                    ?? throw new InvalidDataException("Station Bundle history entry is empty."));
            }
        }

        return entries;
    }

    private async Task<StationBundlePublication> VerifyPublicationAsync(
        string stationId,
        string version,
        CancellationToken cancellationToken)
    {
        var publication = await ReadPublicationAsync(stationId, version, cancellationToken).ConfigureAwait(false);
        _ = await GetAsync(stationId, version, cancellationToken).ConfigureAwait(false);
        if (_bundleTrust is not null)
        {
            var bundleJson = await File.ReadAllTextAsync(
                Path.Combine(VersionDirectory(stationId, version), "station-bundle.json"),
                cancellationToken);
            var decision = _bundleTrust.Validate(new StationBundleTrustRequest(
                stationId,
                version,
                VersionDirectory(stationId, version),
                bundleJson,
                publication.BundleSha256));
            if (!decision.Allowed)
            {
                throw new PackageTrustException(decision.Reason);
            }
        }

        foreach (var key in publication.PlanHashes.Keys)
        {
            var parts = key.Split('@', 2);
            _ = await GetExecutionPlanAsync(stationId, version, parts[0], parts[1], cancellationToken).ConfigureAwait(false);
        }

        return publication;
    }

    private async Task<StationBundlePublication> ReadPublicationAsync(
        string stationId,
        string version,
        CancellationToken cancellationToken)
    {
        ValidateSegment(stationId, nameof(stationId));
        ValidateSegment(version, nameof(version));
        var path = Path.Combine(VersionDirectory(stationId, version), "publication.json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Station Bundle publication '{stationId}@{version}' was not found.", path);
        }

        var publication = JsonSerializer.Deserialize<StationBundlePublication>(
            await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false),
            FlowJson.Options) ?? throw new InvalidDataException("Station Bundle publication is empty.");
        if (publication.StationId != stationId || publication.Version != version)
        {
            throw new InvalidDataException("Station Bundle publication identity mismatch.");
        }

        return publication;
    }

    private string StationDirectory(string stationId)
    {
        ValidateSegment(stationId, nameof(stationId));
        return Path.Combine(_root, stationId);
    }

    private string VersionDirectory(string stationId, string version)
    {
        ValidateSegment(stationId, nameof(stationId));
        ValidateSegment(version, nameof(version));
        return Path.Combine(StationDirectory(stationId), "versions", version);
    }

    private string ActivePath(string stationId) => Path.Combine(StationDirectory(stationId), "active.json");

    private string HistoryPath(string stationId) => Path.Combine(StationDirectory(stationId), "history.jsonl");

    private static string PlanFileName(string flowId, string flowVersion)
    {
        ValidateSegment(flowId, nameof(flowId));
        ValidateSegment(flowVersion, nameof(flowVersion));
        return $"execution-plan-{flowId}-{flowVersion}.json";
    }

    private async Task AppendHistoryAsync(
        string stationId,
        StationBundleHistoryEntry entry,
        CancellationToken cancellationToken)
    {
        var path = HistoryPath(stationId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.AppendAllTextAsync(
            path,
            JsonSerializer.Serialize(entry, HistoryJsonOptions) + Environment.NewLine,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteAtomicAsync(string path, string content, bool overwrite, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, content, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, overwrite);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string ComputePlanHash(ExecutionPlan plan)
    {
        var json = JsonSerializer.Serialize(plan with { PlanHash = string.Empty }, FlowJson.Options);
        return Hash(json);
    }

    private static string NormalizeActor(string? actor) => string.IsNullOrWhiteSpace(actor) ? "system" : actor;

    private static void ValidateSegment(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains("..", StringComparison.Ordinal) ||
            Path.IsPathRooted(value) || value.IndexOfAny(['/', '\\']) >= 0 ||
            value.Any(character => !char.IsLetterOrDigit(character) && character is not '-' and not '_' and not '.'))
        {
            throw new ArgumentException($"Value '{name}' must be a safe version/path segment.", name);
        }
    }
}
