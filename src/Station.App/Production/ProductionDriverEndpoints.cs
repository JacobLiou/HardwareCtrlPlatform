using System.IO;
using Device.DriverHost;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Microsoft.Extensions.Configuration;
using Station.App.Plugin;
using Station.Flow;

namespace Station.App.Production;

public interface IProductionDriverEndpoints
{
    DriverPackageCatalog Catalog { get; }
    Task EnsureStartedAsync(ExecutionPlan plan, CancellationToken cancellationToken = default);
    IDriverEndpoint GetEndpoint(ResolvedDeviceBinding device);
    Task StopAsync();
}

public sealed class ProductionDriverHostManager : IProductionDriverEndpoints, IAsyncDisposable
{
    private readonly IConfiguration _configuration;
    private readonly PluginRuntimeHost? _pluginRuntime;
    private readonly Dictionary<string, DriverHostSupervisor> _supervisors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IDriverEndpoint> _endpoints = new(StringComparer.OrdinalIgnoreCase);

    public ProductionDriverHostManager(IConfiguration configuration, PluginRuntimeHost? pluginRuntime = null)
    {
        _configuration = configuration;
        _pluginRuntime = pluginRuntime;
        Catalog = new DriverPackageCatalog();
        Catalog.Scan(ResolvePackageRoot(), PackageTrustConfiguration.Create(_configuration));
    }

    public DriverPackageCatalog Catalog { get; }

    public IReadOnlyDictionary<string, int> ProcessIds => _supervisors
        .Where(pair => pair.Value.ProcessId is not null)
        .ToDictionary(pair => pair.Key, pair => pair.Value.ProcessId!.Value, StringComparer.OrdinalIgnoreCase);

    public async Task EnsureStartedAsync(ExecutionPlan plan, CancellationToken cancellationToken = default)
    {
        foreach (var device in plan.Aliases.Values)
        {
            var key = Key(device.DriverId, device.DriverVersion);
            if (_endpoints.ContainsKey(key))
            {
                continue;
            }

            if (_pluginRuntime?.Endpoint is not null &&
                _pluginRuntime.Instance is { } instance &&
                string.Equals(instance.Definition.DriverId, device.DriverId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(instance.Definition.DriverVersion, device.DriverVersion, StringComparison.OrdinalIgnoreCase))
            {
                _endpoints[key] = _pluginRuntime.Endpoint;
                continue;
            }

            var package = Catalog.GetRequired(device.DriverId, device.DriverVersion);
            var supervisor = new DriverHostSupervisor(CreateStartInfo(package));
            _supervisors[key] = supervisor;
            _endpoints[key] = await supervisor.StartAsync(cancellationToken);
        }
    }

    public IDriverEndpoint GetEndpoint(ResolvedDeviceBinding device) =>
        _endpoints.TryGetValue(Key(device.DriverId, device.DriverVersion), out var endpoint)
            ? endpoint
            : throw new InvalidOperationException($"Driver endpoint '{device.DriverId}@{device.DriverVersion}' has not been started.");

    public DriverCapabilityDocument ResolveContract(string driverId, string version) =>
        Catalog.GetRequired(driverId, version).Contract.Capabilities;

    public async Task StopAsync()
    {
        foreach (var supervisor in _supervisors.Values)
        {
            await supervisor.StopAsync();
        }

        _supervisors.Clear();
        _endpoints.Clear();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private DriverHostStartInfo CreateStartInfo(DriverPackageInfo package)
    {
        var pipeName = $"station-production-{Guid.NewGuid():N}";
        var entryPoint = ResolveEntryPoint(package);
        return new DriverHostStartInfo(
            entryPoint,
            $"--pipe \"{pipeName}\" --manifest \"{package.ManifestPath}\"",
            pipeName,
            package.DriverId,
            package.DriverVersion,
            Path.GetDirectoryName(entryPoint)!,
            package.ContractVersion,
            StartupTimeout: TimeSpan.FromMilliseconds(GetInt("Plugin:StartupTimeoutMs", 5000)),
            ConnectionTimeout: TimeSpan.FromMilliseconds(GetInt("Plugin:ConnectionTimeoutMs", 300)),
            HeartbeatInterval: TimeSpan.FromMilliseconds(GetInt("Plugin:HeartbeatIntervalMs", 500)));
    }

    private static string ResolveEntryPoint(DriverPackageInfo package)
    {
        var fileName = package.Contract.Manifest.EntryPoint + ".exe";
        var candidates = new[]
        {
            Path.Combine(package.PackageDirectory, fileName),
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.Combine(package.PackageDirectory, "bin", "Debug", "net8.0", fileName),
            Path.Combine(package.PackageDirectory, "bin", "Release", "net8.0", fileName)
        };
        return candidates.FirstOrDefault(File.Exists) ??
            throw new FileNotFoundException($"Could not locate driver host entry point '{fileName}'.", candidates[0]);
    }

    private string ResolvePackageRoot()
    {
        var configured = _configuration["Plugin:PackageRoot"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(AppContext.BaseDirectory, configured));
        }

        var local = Path.Combine(AppContext.BaseDirectory, "drivers");
        if (Directory.Exists(local))
        {
            return local;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HardwareCtrlTool.sln")))
            {
                var root = Path.Combine(directory.FullName, "drivers");
                if (Directory.Exists(root))
                {
                    return root;
                }
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate a driver package root.");
    }

    private int GetInt(string key, int fallback) =>
        int.TryParse(_configuration[key], out var value) ? value : fallback;

    private static string Key(string driverId, string version) => $"{driverId}@{version}";
}
