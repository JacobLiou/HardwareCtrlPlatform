namespace Device.Plugin.Contracts;

public sealed record DriverPackageManifest(
    string ContractVersion,
    string DriverId,
    string DriverVersion,
    string DisplayName,
    string Runtime,
    string Architecture,
    string EntryPoint,
    IReadOnlyList<string> DeviceModels,
    string CapabilitiesFile);
