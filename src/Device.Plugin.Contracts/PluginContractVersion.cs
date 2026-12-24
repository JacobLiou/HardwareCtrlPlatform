namespace Device.Plugin.Contracts;

public static class PluginContractVersion
{
    public const string Current = "0.1";

    public static bool IsSupported(string? version) =>
        string.Equals(version, Current, StringComparison.Ordinal);
}
