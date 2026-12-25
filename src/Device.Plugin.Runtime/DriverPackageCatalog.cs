using System.Security.Cryptography;
using System.Text;
using Device.Plugin.Contracts;
using Station.Security;

namespace Device.Plugin.Runtime;

public sealed record DriverPackageInfo(
    DriverContract Contract,
    string PackageDirectory,
    string ManifestPath,
    string DescriptorSha256)
{
    public string DriverId => Contract.Manifest.DriverId;
    public string DriverVersion => Contract.Manifest.DriverVersion;
    public string ContractVersion => Contract.Manifest.ContractVersion;
}

public sealed class DriverPackageCatalog
{
    private IReadOnlyDictionary<string, DriverPackageInfo> _packages =
        new Dictionary<string, DriverPackageInfo>(StringComparer.Ordinal);

    public ContractRegistry Contracts { get; private set; } = new();

    public int Count => _packages.Count;

    public IReadOnlyList<DriverPackageInfo> Packages => _packages.Values
        .OrderBy(package => package.DriverId, StringComparer.OrdinalIgnoreCase)
        .ThenBy(package => package.DriverVersion, StringComparer.Ordinal)
        .ToArray();

    public void Scan(string rootDirectory, IDriverPackageTrustPolicy? trustPolicy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        if (!Directory.Exists(rootDirectory))
        {
            throw new ContractValidationException([$"Driver package root does not exist: {rootDirectory}"]);
        }

        var packages = new Dictionary<string, DriverPackageInfo>(StringComparer.Ordinal);
        var registry = new ContractRegistry();
        var errors = new List<string>();
        var manifestPaths = Directory.EnumerateFiles(rootDirectory, "*.manifest.json", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutputPath(Path.GetRelativePath(rootDirectory, path)))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var manifestPath in manifestPaths)
        {
            try
            {
                var contract = DriverContractLoader.Load(manifestPath);
                var package = CreatePackageInfo(contract, manifestPath);
                if (trustPolicy is not null)
                {
                    var decision = trustPolicy.Validate(new PackageTrustRequest(
                        package.DriverId,
                        package.DriverVersion,
                        package.PackageDirectory,
                        package.ManifestPath,
                        Path.GetFullPath(Path.Combine(package.PackageDirectory, contract.Manifest.CapabilitiesFile)),
                        package.DescriptorSha256));
                    if (!decision.Allowed)
                    {
                        throw new PackageTrustException(decision.Reason);
                    }
                }

                var key = KeyFor(package.DriverId, package.DriverVersion, package.ContractVersion);
                if (packages.TryGetValue(key, out var existing))
                {
                    errors.Add(
                        $"Duplicate driver package {key}: '{existing.PackageDirectory}' and '{package.PackageDirectory}'.");
                    continue;
                }

                registry.Register(contract.Manifest, contract.Capabilities);
                packages.Add(key, package);
            }
            catch (ContractValidationException ex)
            {
                errors.AddRange(ex.Errors.Select(error => $"{manifestPath}: {error}"));
            }
            catch (PackageTrustException ex)
            {
                errors.Add($"{manifestPath}: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{manifestPath}: {ex.Message}");
            }
        }

        if (errors.Count > 0)
        {
            throw new ContractValidationException(errors);
        }

        Contracts = registry;
        _packages = packages;
    }

    public DriverPackageInfo GetRequired(
        string driverId,
        string driverVersion,
        string contractVersion = PluginContractVersion.Current)
    {
        var key = KeyFor(driverId, driverVersion, contractVersion);
        return _packages.TryGetValue(key, out var package)
            ? package
            : throw new KeyNotFoundException($"Driver package not found: {key}.");
    }

    public bool TryGet(
        string driverId,
        string driverVersion,
        out DriverPackageInfo? package,
        string contractVersion = PluginContractVersion.Current) =>
        _packages.TryGetValue(KeyFor(driverId, driverVersion, contractVersion), out package);

    private static DriverPackageInfo CreatePackageInfo(DriverContract contract, string manifestPath)
    {
        var packageDirectory = Path.GetDirectoryName(manifestPath)!;
        var capabilitiesPath = Path.GetFullPath(Path.Combine(
            packageDirectory,
            contract.Manifest.CapabilitiesFile));
        var hash = SHA256.HashData(
            Encoding.UTF8.GetBytes(
                File.ReadAllText(manifestPath) + "\n" + File.ReadAllText(capabilitiesPath)));
        return new DriverPackageInfo(
            contract,
            packageDirectory,
            manifestPath,
            Convert.ToHexString(hash).ToLowerInvariant());
    }

    private static bool IsBuildOutputPath(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment is "bin" or "obj" or ".git" or ".vs");

    private static string KeyFor(string driverId, string driverVersion, string contractVersion) =>
        $"{driverId.Trim().ToLowerInvariant()}|{driverVersion.Trim()}|{contractVersion.Trim()}";
}
