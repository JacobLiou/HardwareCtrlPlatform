using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public static class DriverContractValidator
{
    public static void ValidateAndThrow(
        DriverPackageManifest manifest,
        DriverCapabilityDocument capabilities)
    {
        var errors = Validate(manifest, capabilities);
        if (errors.Count > 0)
        {
            throw new ContractValidationException(errors);
        }
    }

    public static IReadOnlyList<string> Validate(
        DriverPackageManifest manifest,
        DriverCapabilityDocument capabilities)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(capabilities);

        var errors = new List<string>();
        Require(manifest.DriverId, "manifest.driverId", errors);
        Require(manifest.DriverVersion, "manifest.driverVersion", errors);
        Require(manifest.DisplayName, "manifest.displayName", errors);
        Require(manifest.Runtime, "manifest.runtime", errors);
        Require(manifest.Architecture, "manifest.architecture", errors);
        Require(manifest.EntryPoint, "manifest.entryPoint", errors);
        Require(manifest.CapabilitiesFile, "manifest.capabilitiesFile", errors);
        Require(capabilities.DriverId, "capabilities.driverId", errors);
        Require(capabilities.DriverVersion, "capabilities.driverVersion", errors);

        ValidateVersion(manifest.ContractVersion, "manifest.contractVersion", errors);
        ValidateVersion(capabilities.ContractVersion, "capabilities.contractVersion", errors);

        if (!string.Equals(manifest.DriverId, capabilities.DriverId, StringComparison.Ordinal))
        {
            errors.Add("capabilities.driverId must match manifest.driverId.");
        }

        if (!string.Equals(manifest.DriverVersion, capabilities.DriverVersion, StringComparison.Ordinal))
        {
            errors.Add("capabilities.driverVersion must match manifest.driverVersion.");
        }

        if (manifest.DeviceModels is null)
        {
            errors.Add("manifest.deviceModels is required.");
        }
        else if (manifest.DeviceModels.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add("manifest.deviceModels cannot contain empty model names.");
        }
        else if (manifest.DeviceModels.Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.DeviceModels.Count)
        {
            errors.Add("manifest.deviceModels cannot contain duplicates.");
        }

        ValidateConnection(capabilities.Connection, errors);
        ValidateActions(capabilities.Actions, errors);
        ValidateProperties(capabilities.Properties, capabilities.Actions, errors);
        ValidateEvents(capabilities.Events, errors);
        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void ValidateConnection(ConnectionDescriptor? connection, List<string> errors)
    {
        if (connection?.Parameters is null)
        {
            errors.Add("connection.parameters is required.");
            return;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in connection.Parameters)
        {
            var path = $"connection.parameters[{parameter?.Name ?? "<unnamed>"}]";
            if (parameter is null)
            {
                errors.Add("connection.parameters cannot contain null.");
                continue;
            }

            Require(parameter.Name, $"{path}.name", errors);
            Require(parameter.DisplayName, $"{path}.displayName", errors);
            if (!names.Add(parameter.Name))
            {
                errors.Add($"{path}: duplicate connection parameter name.");
            }

            errors.AddRange(ValueSchemaValidator.ValidateSchema(parameter.Schema, $"{path}.schema"));
            if (parameter.DefaultValue is not null)
            {
                errors.AddRange(ValueSchemaValidator.ValidateValue(
                    parameter.DefaultValue,
                    parameter.Schema,
                    $"{path}.defaultValue"));
            }
        }
    }

    private static void ValidateActions(IReadOnlyList<ActionDescriptor>? actions, List<string> errors)
    {
        if (actions is null)
        {
            errors.Add("actions is required.");
            return;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in actions)
        {
            var path = $"actions[{action?.Id ?? "<unnamed>"}]";
            if (action is null)
            {
                errors.Add("actions cannot contain null.");
                continue;
            }

            Require(action.Id, $"{path}.id", errors);
            Require(action.DisplayName, $"{path}.displayName", errors);
            if (!ids.Add(action.Id))
            {
                errors.Add($"{path}: duplicate ActionId.");
            }

            if (!Enum.IsDefined(action.SideEffect))
            {
                errors.Add($"{path}.sideEffect: unsupported value {action.SideEffect}.");
            }

            if (!Enum.IsDefined(action.RetrySafety))
            {
                errors.Add($"{path}.retrySafety: unsupported value {action.RetrySafety}.");
            }

            if (action.SuggestedTimeoutMs <= 0)
            {
                errors.Add($"{path}.suggestedTimeoutMs must be > 0.");
            }

            if (action.Input?.Type != SchemaType.Object)
            {
                errors.Add($"{path}.input must be an object schema.");
            }

            errors.AddRange(ValueSchemaValidator.ValidateSchema(action.Input, $"{path}.input"));
            errors.AddRange(ValueSchemaValidator.ValidateSchema(action.Output, $"{path}.output"));
        }
    }

    private static void ValidateProperties(
        IReadOnlyList<PropertyDescriptor>? properties,
        IReadOnlyList<ActionDescriptor> actions,
        List<string> errors)
    {
        if (properties is null)
        {
            errors.Add("properties is required.");
            return;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in properties)
        {
            var path = $"properties[{property?.Id ?? "<unnamed>"}]";
            if (property is null)
            {
                errors.Add("properties cannot contain null.");
                continue;
            }

            Require(property.Id, $"{path}.id", errors);
            Require(property.DisplayName, $"{path}.displayName", errors);
            if (!ids.Add(property.Id))
            {
                errors.Add($"{path}: duplicate PropertyId.");
            }

            if (!Enum.IsDefined(property.Access))
            {
                errors.Add($"{path}.access: unsupported value {property.Access}.");
            }

            if (property.RecommendedPollMs <= 0)
            {
                errors.Add($"{path}.recommendedPollMs must be > 0.");
            }

            errors.AddRange(ValueSchemaValidator.ValidateSchema(property.Value, $"{path}.value"));
            ValidatePropertyBinding(property.Read, true, actions, $"{path}.read", errors);
            ValidatePropertyBinding(property.Write, false, actions, $"{path}.write", errors);
            if (property.Access == PropertyAccess.Read && property.Write is not null)
            {
                errors.Add($"{path}.write: read-only property cannot declare a write binding.");
            }
        }
    }

    private static void ValidatePropertyBinding(
        PropertyActionBinding? binding,
        bool isRead,
        IReadOnlyList<ActionDescriptor> actions,
        string path,
        List<string> errors)
    {
        if (binding is null)
        {
            return;
        }

        var action = actions.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, binding.ActionId, StringComparison.OrdinalIgnoreCase));
        if (action is null)
        {
            errors.Add($"{path}.actionId: action '{binding.ActionId}' is not declared.");
            return;
        }

        if (binding.FixedArguments is not null)
        {
            errors.AddRange(ValueSchemaValidator.ValidateValue(
                binding.FixedArguments,
                action.Input,
                $"{path}.fixedArguments"));
        }

        if (binding.ValuePath is not null)
        {
            var schema = isRead ? action.Output : action.Input;
            var rootName = binding.ValuePath.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (schema.Type != SchemaType.Object || schema.Properties is null ||
                !schema.Properties.ContainsKey(rootName ?? string.Empty))
            {
                errors.Add($"{path}.valuePath: '{binding.ValuePath}' is not declared in the action schema.");
            }
        }
    }

    private static void ValidateEvents(IReadOnlyList<EventDescriptor>? events, List<string> errors)
    {
        if (events is null)
        {
            errors.Add("events is required.");
            return;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var eventDescriptor in events)
        {
            var path = $"events[{eventDescriptor?.Id ?? "<unnamed>"}]";
            if (eventDescriptor is null)
            {
                errors.Add("events cannot contain null.");
                continue;
            }

            Require(eventDescriptor.Id, $"{path}.id", errors);
            Require(eventDescriptor.DisplayName, $"{path}.displayName", errors);
            if (!ids.Add(eventDescriptor.Id))
            {
                errors.Add($"{path}: duplicate EventId.");
            }

            errors.AddRange(ValueSchemaValidator.ValidateSchema(eventDescriptor.Payload, $"{path}.payload"));
        }
    }

    private static void ValidateVersion(string? version, string path, List<string> errors)
    {
        Require(version, path, errors);
        if (!PluginContractVersion.IsSupported(version))
        {
            errors.Add($"{path}: unsupported contract version '{version}'.");
        }
    }

    private static void Require(string? value, string path, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{path} is required.");
        }
    }
}
