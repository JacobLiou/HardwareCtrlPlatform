using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public enum DeviceInstanceState
{
    Offline,
    Online,
    Fault
}

public sealed record DeviceInstanceDefinition(
    string InstanceId,
    string DriverId,
    string DriverVersion,
    IReadOnlyDictionary<string, JsonElement?>? ConnectionValues = null,
    IReadOnlyDictionary<string, string>? SecretReferences = null,
    string? ResourceKey = null)
{
    public string EffectiveResourceKey =>
        string.IsNullOrWhiteSpace(ResourceKey) ? InstanceId : ResourceKey;
}

public sealed record DeviceInstance(
    DeviceInstanceDefinition Definition,
    DriverPackageInfo Package,
    DeviceInstanceState State = DeviceInstanceState.Offline);

public sealed record DeviceInstanceSnapshot(
    string InstanceId,
    string DriverId,
    string DriverVersion,
    string ResourceKey,
    DeviceInstanceState State,
    IReadOnlyDictionary<string, JsonElement?> ConnectionValues);

public sealed record DeviceAliasBinding(string Alias, string DeviceInstanceId);

public sealed class DeviceInstanceRegistry
{
    private readonly DriverPackageCatalog _packages;
    private readonly Dictionary<string, DeviceInstance> _instances = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);

    public DeviceInstanceRegistry(DriverPackageCatalog packages)
    {
        _packages = packages ?? throw new ArgumentNullException(nameof(packages));
    }

    public int Count => _instances.Count;

    public DeviceInstance Register(DeviceInstanceDefinition definition)
    {
        var errors = Validate(definition);
        if (errors.Count > 0)
        {
            throw new ContractValidationException(errors);
        }

        var package = _packages.GetRequired(definition.DriverId, definition.DriverVersion);
        var instance = new DeviceInstance(definition, package);
        _instances.Add(definition.InstanceId, instance);
        return instance;
    }

    public DeviceInstance GetRequired(string instanceId) =>
        _instances.TryGetValue(instanceId, out var instance)
            ? instance
            : throw new KeyNotFoundException($"Device instance not found: {instanceId}.");

    public DeviceInstance GetRequiredByAlias(string alias) =>
        _aliases.TryGetValue(alias, out var instanceId)
            ? GetRequired(instanceId)
            : throw new KeyNotFoundException($"Device alias is not bound: {alias}.");

    public DeviceAliasBinding BindAlias(string alias, string instanceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        GetRequired(instanceId);
        _aliases[alias] = instanceId;
        return new DeviceAliasBinding(alias, instanceId);
    }

    public bool UnbindAlias(string alias) => _aliases.Remove(alias);

    public IReadOnlyList<DeviceAliasBinding> AliasBindings() => _aliases
        .Select(pair => new DeviceAliasBinding(pair.Key, pair.Value))
        .OrderBy(binding => binding.Alias, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public IReadOnlyList<DeviceInstanceSnapshot> Snapshots() => _instances.Values
        .Select(CreateSnapshot)
        .OrderBy(snapshot => snapshot.InstanceId, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private IReadOnlyList<string> Validate(DeviceInstanceDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(definition.InstanceId))
        {
            errors.Add("instanceId is required.");
        }
        else if (_instances.ContainsKey(definition.InstanceId))
        {
            errors.Add($"Device instance already registered: {definition.InstanceId}.");
        }

        if (string.IsNullOrWhiteSpace(definition.DriverId))
        {
            errors.Add("driverId is required.");
        }

        if (string.IsNullOrWhiteSpace(definition.DriverVersion))
        {
            errors.Add("driverVersion is required.");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        if (!_packages.TryGet(definition.DriverId, definition.DriverVersion, out var package) || package is null)
        {
            errors.Add($"Driver package not found: {definition.DriverId}@{definition.DriverVersion}.");
            return errors;
        }

        var values = definition.ConnectionValues ?? new Dictionary<string, JsonElement?>();
        var secretReferences = definition.SecretReferences ?? new Dictionary<string, string>();
        var parameters = package.Contract.Capabilities.Connection.Parameters;

        foreach (var key in values.Keys)
        {
            if (parameters.All(parameter => !string.Equals(parameter.Name, key, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Unknown connection parameter '{key}' for {definition.DriverId}@{definition.DriverVersion}.");
            }
        }

        foreach (var key in secretReferences.Keys)
        {
            if (parameters.All(parameter => !string.Equals(parameter.Name, key, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Unknown secret reference parameter '{key}' for {definition.DriverId}@{definition.DriverVersion}.");
            }
        }

        foreach (var parameter in parameters)
        {
            var hasValue = TryGet(values, parameter.Name, out var value);
            var hasSecretReference = TryGet(secretReferences, parameter.Name, out var secretReference);

            if (parameter.Secret && hasValue)
            {
                errors.Add($"Connection parameter '{parameter.Name}' is secret and must use SecretRef, not a plain value.");
            }

            if (!parameter.Secret && hasSecretReference)
            {
                errors.Add($"Connection parameter '{parameter.Name}' is not secret and cannot use SecretRef.");
            }

            if (hasSecretReference && string.IsNullOrWhiteSpace(secretReference))
            {
                errors.Add($"SecretRef for '{parameter.Name}' cannot be empty.");
            }

            if (parameter.Required &&
                !hasValue &&
                !hasSecretReference &&
                parameter.DefaultValue is null)
            {
                errors.Add($"Required connection parameter '{parameter.Name}' is missing.");
            }

            if (hasValue && !parameter.Secret)
            {
                errors.AddRange(ValueSchemaValidator.ValidateValue(
                    value,
                    parameter.Schema,
                    $"connection.{parameter.Name}"));
            }
        }

        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static DeviceInstanceSnapshot CreateSnapshot(DeviceInstance instance)
    {
        var secretNames = instance.Package.Contract.Capabilities.Connection.Parameters
            .Where(parameter => parameter.Secret)
            .Select(parameter => parameter.Name)
            .ToArray();
        var publicValues = (instance.Definition.ConnectionValues ?? new Dictionary<string, JsonElement?>())
            .Where(pair => secretNames.All(name => !string.Equals(name, pair.Key, StringComparison.OrdinalIgnoreCase)))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

        return new DeviceInstanceSnapshot(
            instance.Definition.InstanceId,
            instance.Definition.DriverId,
            instance.Definition.DriverVersion,
            instance.Definition.EffectiveResourceKey,
            instance.State,
            publicValues);
    }

    private static bool TryGet<T>(
        IReadOnlyDictionary<string, T> values,
        string name,
        out T? value)
    {
        if (values.TryGetValue(name, out value))
        {
            return true;
        }

        foreach (var pair in values)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
