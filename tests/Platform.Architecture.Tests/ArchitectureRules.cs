namespace Platform.Architecture.Tests;

internal static class ArchitectureRules
{
    private static readonly HashSet<string> ForbiddenPluginReferences = new(StringComparer.OrdinalIgnoreCase)
    {
        "Device.Client",
        "Device.Server",
        "Device.Hosting",
        "Device.Drivers.Udl",
        "Device.Drivers.Samples",
        "Device.Simulators"
    };

    public static IReadOnlyList<string> FindForbiddenReferences(
        string projectName,
        IEnumerable<string> references)
    {
        var referenceNames = references
            .Select(reference => Path.GetFileNameWithoutExtension(reference))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();

        if (projectName.Equals("Device.Plugin.Contracts", StringComparison.OrdinalIgnoreCase))
        {
            return referenceNames
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => $"{projectName} must remain BCL-only; found {name}.")
                .ToArray();
        }

        if (projectName.Equals("Device.Driver.Sdk", StringComparison.OrdinalIgnoreCase))
        {
            return referenceNames
                .Where(name => !name.Equals("Device.Plugin.Contracts", StringComparison.OrdinalIgnoreCase))
                .Select(name => $"{projectName} may only reference Device.Plugin.Contracts; found {name}.")
                .ToArray();
        }

        var isFlow = projectName.StartsWith("Station.Flow.", StringComparison.OrdinalIgnoreCase);
        var isPlugin = projectName.StartsWith("Device.Plugin.", StringComparison.OrdinalIgnoreCase);
        var isDriverHost = projectName.Equals("Device.DriverHost", StringComparison.OrdinalIgnoreCase);
        if (!isFlow && !isPlugin && !isDriverHost)
        {
            return [];
        }

        return referenceNames
            .Where(name => ForbiddenPluginReferences.Contains(name) ||
                (isFlow && name.Equals("Device.DriverHost", StringComparison.OrdinalIgnoreCase)) ||
                (isDriverHost && name.StartsWith("Station.", StringComparison.OrdinalIgnoreCase)))
            .Select(name => $"{projectName} must not reference {name}.")
            .ToArray();
    }

    public static bool ContainsLegacyAdapterDeclaration(string sourceText) =>
        sourceText.Contains("namespace Device.Adapters.Legacy", StringComparison.Ordinal) ||
        sourceText.Contains("LegacyDriverEndpoint", StringComparison.Ordinal) ||
        sourceText.Contains("LegacyDriverAdapter", StringComparison.Ordinal);

    public static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HardwareCtrlTool.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate HardwareCtrlTool.sln above the test host directory.");
    }
}
