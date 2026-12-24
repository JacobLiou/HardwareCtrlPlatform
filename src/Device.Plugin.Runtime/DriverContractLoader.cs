using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public static class DriverContractLoader
{
    public static DriverContract Load(string manifestPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        var fullManifestPath = Path.GetFullPath(manifestPath);
        var manifest = Deserialize<DriverPackageManifest>(fullManifestPath);
        var capabilitiesPath = ResolveCapabilitiesPath(fullManifestPath, manifest.CapabilitiesFile);
        var capabilities = Deserialize<DriverCapabilityDocument>(capabilitiesPath);
        DriverContractValidator.ValidateAndThrow(manifest, capabilities);
        return new DriverContract(manifest, capabilities);
    }

    private static string ResolveCapabilitiesPath(string manifestPath, string? capabilitiesFile)
    {
        if (string.IsNullOrWhiteSpace(capabilitiesFile))
        {
            throw new ContractValidationException(["manifest.capabilitiesFile is required."]);
        }

        if (Path.IsPathRooted(capabilitiesFile))
        {
            throw new ContractValidationException(["manifest.capabilitiesFile must be a package-relative path."]);
        }

        var packageRoot = Path.GetDirectoryName(manifestPath)
            ?? throw new ContractValidationException(["manifest path has no package directory."]);
        var fullPath = Path.GetFullPath(Path.Combine(packageRoot, capabilitiesFile));
        var rootPrefix = packageRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ContractValidationException([
                $"manifest.capabilitiesFile escapes the package directory: {capabilitiesFile}"]);
        }

        return fullPath;
    }

    private static T Deserialize<T>(string path)
    {
        try
        {
            var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), PluginJson.Options);
            return value ?? throw new ContractValidationException([$"{path}: document is empty."]);
        }
        catch (ContractValidationException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            throw new ContractValidationException([$"{path}: {ex.Message}"]);
        }
    }
}
