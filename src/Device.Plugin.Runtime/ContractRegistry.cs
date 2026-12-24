using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public sealed record DriverContract(
    DriverPackageManifest Manifest,
    DriverCapabilityDocument Capabilities)
{
    public ActionDescriptor GetAction(string actionId) =>
        Capabilities.Actions.FirstOrDefault(action =>
            string.Equals(action.Id, actionId, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException(
            $"Action '{actionId}' was not found for {Manifest.DriverId}@{Manifest.DriverVersion}.");

    public PropertyDescriptor GetProperty(string propertyId) =>
        Capabilities.Properties.FirstOrDefault(property =>
            string.Equals(property.Id, propertyId, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException(
            $"Property '{propertyId}' was not found for {Manifest.DriverId}@{Manifest.DriverVersion}.");

    public EventDescriptor GetEvent(string eventId) =>
        Capabilities.Events.FirstOrDefault(eventDescriptor =>
            string.Equals(eventDescriptor.Id, eventId, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException(
            $"Event '{eventId}' was not found for {Manifest.DriverId}@{Manifest.DriverVersion}.");
}

public sealed class ContractRegistry
{
    private readonly Dictionary<string, DriverContract> _contracts = new(StringComparer.Ordinal);

    public int Count => _contracts.Count;

    public DriverContract Register(DriverPackageManifest manifest, DriverCapabilityDocument capabilities)
    {
        DriverContractValidator.ValidateAndThrow(manifest, capabilities);
        var key = KeyFor(manifest.DriverId, manifest.DriverVersion, manifest.ContractVersion);
        if (_contracts.ContainsKey(key))
        {
            throw new ContractValidationException([
                $"Driver contract already registered: {key}."]);
        }

        var contract = new DriverContract(manifest, capabilities);
        _contracts.Add(key, contract);
        return contract;
    }

    public DriverContract LoadAndRegister(string manifestPath)
    {
        var contract = DriverContractLoader.Load(manifestPath);
        return Register(contract.Manifest, contract.Capabilities);
    }

    public DriverContract GetRequired(string driverId, string driverVersion, string contractVersion = PluginContractVersion.Current)
    {
        var key = KeyFor(driverId, driverVersion, contractVersion);
        return _contracts.TryGetValue(key, out var contract)
            ? contract
            : throw new KeyNotFoundException($"Driver contract not found: {key}.");
    }

    public bool TryGet(
        string driverId,
        string driverVersion,
        out DriverContract? contract,
        string contractVersion = PluginContractVersion.Current) =>
        _contracts.TryGetValue(KeyFor(driverId, driverVersion, contractVersion), out contract);

    public IReadOnlyList<DriverContract> List() => _contracts.Values
        .OrderBy(contract => contract.Manifest.DriverId, StringComparer.OrdinalIgnoreCase)
        .ThenBy(contract => contract.Manifest.DriverVersion, StringComparer.Ordinal)
        .ToArray();

    private static string KeyFor(string driverId, string driverVersion, string contractVersion) =>
        $"{driverId.Trim().ToLowerInvariant()}|{driverVersion.Trim()}|{contractVersion.Trim()}";
}
