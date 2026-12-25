using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Semantics;

public static class SemanticCompatibilityEvaluator
{
    public static SemanticCompatibilityReport Evaluate(
        SemanticProfileDefinition profile,
        SemanticDriverMapping mapping,
        DriverCapabilityDocument contract)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var privateExtensions = new List<string>();
        if (mapping.ProfileId != profile.ProfileId || mapping.ProfileVersion != profile.Version)
        {
            errors.Add($"Driver mapping profile mismatch: expected '{profile.ProfileId}@{profile.Version}'.");
        }

        foreach (var semantic in profile.Actions.Where(item => item.Standard))
        {
            if (!mapping.Actions.TryGetValue(semantic.SemanticId, out var actionId))
            {
                errors.Add($"Standard action '{semantic.SemanticId}' is not mapped.");
                continue;
            }

            var action = contract.Actions.FirstOrDefault(item => item.Id == actionId);
            if (action is null)
            {
                errors.Add($"Mapped Action '{actionId}' was not found in '{contract.DriverId}@{contract.DriverVersion}'.");
                continue;
            }

            if (action.SideEffect != semantic.SideEffect)
            {
                errors.Add($"Action '{semantic.SemanticId}' has incompatible side effects.");
            }

            if (semantic.RetrySafety != RetrySafety.NotAllowed && action.RetrySafety == RetrySafety.NotAllowed)
            {
                errors.Add($"Action '{semantic.SemanticId}' requires retry semantics that the driver does not provide.");
            }

            CompareSchema(
                semantic.Input,
                action.Input,
                $"action '{semantic.SemanticId}' input",
                mapping.ConversionMap.GetValueOrDefault($"{semantic.SemanticId}:input"),
                errors,
                warnings,
                output: false);
            CompareSchema(
                semantic.Output,
                action.Output,
                $"action '{semantic.SemanticId}' output",
                mapping.ConversionMap.GetValueOrDefault($"{semantic.SemanticId}:output"),
                errors,
                warnings,
                output: true);
        }

        foreach (var semantic in profile.Properties.Where(item => item.Standard))
        {
            if (!mapping.Properties.TryGetValue(semantic.SemanticId, out var propertyId))
            {
                errors.Add($"Standard property '{semantic.SemanticId}' is not mapped.");
                continue;
            }

            var property = contract.Properties.FirstOrDefault(item => item.Id == propertyId);
            if (property is null)
            {
                errors.Add($"Mapped Property '{propertyId}' was not found.");
                continue;
            }

            if (semantic.Access == PropertyAccess.ReadWrite && property.Access == PropertyAccess.Read)
            {
                errors.Add($"Property '{semantic.SemanticId}' requires write access.");
            }

            if (semantic.Access == PropertyAccess.Read && property.Access == PropertyAccess.Write)
            {
                errors.Add($"Property '{semantic.SemanticId}' requires read access.");
            }

            CompareSchema(
                semantic.Value,
                property.Value,
                $"property '{semantic.SemanticId}' value",
                mapping.ConversionMap.GetValueOrDefault($"{semantic.SemanticId}:value"),
                errors,
                warnings,
                output: true);
        }

        foreach (var semantic in profile.Events.Where(item => item.Standard))
        {
            if (!mapping.Events.TryGetValue(semantic.SemanticId, out var eventId))
            {
                errors.Add($"Standard event '{semantic.SemanticId}' is not mapped.");
                continue;
            }

            var eventDescriptor = contract.Events.FirstOrDefault(item => item.Id == eventId);
            if (eventDescriptor is null)
            {
                errors.Add($"Mapped Event '{eventId}' was not found.");
                continue;
            }

            CompareSchema(
                semantic.Payload,
                eventDescriptor.Payload,
                $"event '{semantic.SemanticId}' payload",
                mapping.ConversionMap.GetValueOrDefault($"{semantic.SemanticId}:payload"),
                errors,
                warnings,
                output: true);
        }

        foreach (var semanticError in profile.Errors)
        {
            if (!mapping.Errors.ContainsKey(semanticError.Code))
            {
                errors.Add($"Error mapping '{semanticError.Code}' is missing.");
            }
        }

        foreach (var privateAction in mapping.PrivateActionIds)
        {
            if (contract.Actions.All(action => action.Id != privateAction))
            {
                errors.Add($"Private action '{privateAction}' was declared but not found in the driver contract.");
                continue;
            }

            privateExtensions.Add(privateAction);
            warnings.Add($"Private action '{privateAction}' is not a standard replaceable capability.");
        }

        var mappedActionIds = mapping.Actions.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var action in contract.Actions.Where(action =>
            !mappedActionIds.Contains(action.Id) && !mapping.PrivateActionIds.Contains(action.Id, StringComparer.OrdinalIgnoreCase)))
        {
            privateExtensions.Add(action.Id);
            warnings.Add($"Driver action '{action.Id}' is not mapped as a standard capability and must not be treated as replaceable.");
        }

        return new SemanticCompatibilityReport(
            profile.ProfileId,
            contract.DriverId,
            contract.DriverVersion,
            errors.Distinct().ToArray(),
            warnings.Distinct().ToArray(),
            privateExtensions.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static void CompareSchema(
        ValueSchema expected,
        ValueSchema actual,
        string path,
        FlowBindingConversion? conversion,
        List<string> errors,
        List<string> warnings,
        bool output)
    {
        if (expected.Type != actual.Type)
        {
            var numericWidening = expected.Type == SchemaType.Number && actual.Type == SchemaType.Integer;
            var conversionAllowed = conversion switch
            {
                FlowBindingConversion.Json => true,
                FlowBindingConversion.ToString => expected.Type == SchemaType.String,
                FlowBindingConversion.ToNumber => expected.Type is SchemaType.Number or SchemaType.Integer &&
                    (actual.Type is SchemaType.String or SchemaType.Integer or SchemaType.Number),
                FlowBindingConversion.ToBoolean => expected.Type == SchemaType.Boolean &&
                    (actual.Type == SchemaType.String || actual.Type == SchemaType.Boolean),
                _ => false
            };
            if (!numericWidening && !conversionAllowed)
            {
                errors.Add($"{path}: schema type mismatch '{expected.Type}' vs '{actual.Type}'.");
            }
        }

        if (!string.IsNullOrWhiteSpace(expected.Unit) && !string.Equals(expected.Unit, actual.Unit, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"{path}: unit mismatch '{expected.Unit}' vs '{actual.Unit}'.");
        }

        if (!expected.Nullable && actual.Nullable)
        {
            if (output)
            {
                errors.Add($"{path}: driver output may be null while the semantic value is required.");
            }
            else
            {
                warnings.Add($"{path}: driver accepts nullable input while the semantic input is required.");
            }
        }

        if (expected.Minimum is { } expectedMinimum && actual.Minimum is { } actualMinimum && expectedMinimum < actualMinimum)
        {
            errors.Add($"{path}: driver minimum is stricter than the semantic minimum.");
        }

        if (expected.Maximum is { } expectedMaximum && actual.Maximum is { } actualMaximum && expectedMaximum > actualMaximum)
        {
            errors.Add($"{path}: driver maximum is stricter than the semantic maximum.");
        }

        if (expected.EnumValues is { Count: > 0 } expectedValues)
        {
            if (actual.EnumValues is null)
            {
                errors.Add($"{path}: driver does not declare the semantic enum values.");
            }
            else if (expectedValues.Any(value => actual.EnumValues.All(option => option.ToString() != value.ToString())))
            {
                errors.Add($"{path}: driver enum values do not cover the semantic values.");
            }
        }

        if (expected.Properties is { Count: > 0 } expectedProperties)
        {
            foreach (var property in expectedProperties)
            {
                if (actual.Properties is null || !actual.Properties.TryGetValue(property.Key, out var actualProperty))
                {
                    errors.Add($"{path}.{property.Key}: mapped property is missing.");
                    continue;
                }

                CompareSchema(property.Value, actualProperty, $"{path}.{property.Key}", conversion, errors, warnings, output);
            }
        }

        foreach (var required in expected.Required ?? [])
        {
            if (actual.Required?.Contains(required, StringComparer.OrdinalIgnoreCase) == true)
            {
                continue;
            }

            if (output)
            {
                errors.Add($"{path}.{required}: driver may omit a required semantic output field.");
            }
            else
            {
                warnings.Add($"{path}.{required}: driver does not require the semantic input field.");
            }
        }

        if (expected.MinLength is { } expectedMinLength && actual.MinLength is { } actualMinLength && expectedMinLength < actualMinLength)
        {
            errors.Add($"{path}: driver minimum length is stricter.");
        }

        if (expected.MaxLength is { } expectedMaxLength && actual.MaxLength is { } actualMaxLength && expectedMaxLength > actualMaxLength)
        {
            errors.Add($"{path}: driver maximum length is stricter.");
        }

        if (expected.MinItems is { } expectedMinItems && actual.MinItems is { } actualMinItems && expectedMinItems < actualMinItems)
        {
            errors.Add($"{path}: driver minimum item count is stricter.");
        }

        if (expected.MaxItems is { } expectedMaxItems && actual.MaxItems is { } actualMaxItems && expectedMaxItems > actualMaxItems)
        {
            errors.Add($"{path}: driver maximum item count is stricter.");
        }

        if (expected.Items is not null && actual.Items is not null)
        {
            CompareSchema(expected.Items, actual.Items, $"{path}[]", conversion, errors, warnings, output);
        }
    }
}
