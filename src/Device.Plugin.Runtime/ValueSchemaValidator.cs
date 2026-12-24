using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public static class ValueSchemaValidator
{
    private const int MaxDepth = 64;

    public static IReadOnlyList<string> ValidateSchema(ValueSchema? schema, string path = "$") =>
        ValidateSchemaCore(schema, path, 0);

    public static IReadOnlyList<string> ValidateValue(JsonElement? value, ValueSchema? schema, string path = "$")
    {
        if (schema is null)
        {
            return [$"{path}: schema is required."];
        }

        if (value is null || value.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return schema.Nullable || schema.Type == SchemaType.Null
                ? []
                : [$"{path}: null is not allowed."];
        }

        var current = value.Value;
        var errors = new List<string>();
        switch (schema.Type)
        {
            case SchemaType.Null:
                errors.Add($"{path}: expected null.");
                break;
            case SchemaType.Boolean:
                RequireKind(current, JsonValueKind.True, JsonValueKind.False, schema.Type, path, errors);
                break;
            case SchemaType.Integer:
                if (current.ValueKind != JsonValueKind.Number || !current.TryGetInt64(out _))
                {
                    errors.Add($"{path}: expected integer.");
                }
                break;
            case SchemaType.Number:
                if (current.ValueKind != JsonValueKind.Number ||
                    !current.TryGetDouble(out var number) ||
                    !double.IsFinite(number))
                {
                    errors.Add($"{path}: expected finite number.");
                }
                break;
            case SchemaType.String:
                if (current.ValueKind != JsonValueKind.String)
                {
                    errors.Add($"{path}: expected string.");
                }
                else
                {
                    var text = current.GetString() ?? string.Empty;
                    CheckLength(text.Length, schema.MinLength, schema.MaxLength, path, errors);
                }
                break;
            case SchemaType.Object:
                ValidateObject(current, schema, path, errors);
                break;
            case SchemaType.Array:
                ValidateArray(current, schema, path, errors);
                break;
            default:
                errors.Add($"{path}: unsupported schema type {schema.Type}.");
                break;
        }

        if (current.ValueKind == JsonValueKind.Number &&
            current.TryGetDouble(out var numeric) &&
            schema.Type is SchemaType.Integer or SchemaType.Number)
        {
            CheckNumberRange(numeric, schema, path, errors);
        }

        if (schema.EnumValues is { Count: > 0 } &&
            !schema.EnumValues.Any(option => Canonical(option) == Canonical(current)))
        {
            errors.Add($"{path}: value is not one of the declared enumValues.");
        }

        return errors;
    }

    private static IReadOnlyList<string> ValidateSchemaCore(ValueSchema? schema, string path, int depth)
    {
        if (schema is null)
        {
            return [$"{path}: schema is required."];
        }

        if (depth > MaxDepth)
        {
            return [$"{path}: schema nesting exceeds {MaxDepth}."];
        }

        var errors = new List<string>();
        if (!Enum.IsDefined(schema.Type))
        {
            errors.Add($"{path}.type: unsupported value {schema.Type}.");
        }

        if (schema.Type == SchemaType.Object)
        {
            if (schema.Properties is not null)
            {
                foreach (var property in schema.Properties)
                {
                    if (string.IsNullOrWhiteSpace(property.Key))
                    {
                        errors.Add($"{path}.properties: property name is required.");
                        continue;
                    }

                    errors.AddRange(ValidateSchemaCore(property.Value, $"{path}.{property.Key}", depth + 1));
                }
            }

            if (schema.Required is not null)
            {
                if (schema.Required.Distinct(StringComparer.Ordinal).Count() != schema.Required.Count)
                {
                    errors.Add($"{path}.required: duplicate property names.");
                }

                foreach (var required in schema.Required)
                {
                    if (schema.Properties is null)
                    {
                        errors.Add($"{path}.required: '{required}' requires an explicit properties object.");
                    }
                    else if (!schema.Properties.ContainsKey(required))
                    {
                        errors.Add($"{path}.required: '{required}' is not declared in properties.");
                    }
                }
            }
        }
        else if (schema.Properties is not null || schema.Required is not null)
        {
            errors.Add($"{path}: properties/required are only valid for object schemas.");
        }

        if (schema.Type == SchemaType.Array)
        {
            if (schema.Items is null)
            {
                errors.Add($"{path}.items: array item schema is required.");
            }
            else
            {
                errors.AddRange(ValidateSchemaCore(schema.Items, $"{path}[]", depth + 1));
            }
        }
        else if (schema.Items is not null)
        {
            errors.Add($"{path}.items: only valid for array schemas.");
        }

        if (schema.Type is not (SchemaType.Integer or SchemaType.Number) &&
            (schema.Minimum is not null || schema.Maximum is not null))
        {
            errors.Add($"{path}: minimum/maximum are only valid for numeric schemas.");
        }

        if (schema.Minimum is not null && schema.Maximum is not null && schema.Minimum > schema.Maximum)
        {
            errors.Add($"{path}: minimum must be <= maximum.");
        }

        if (schema.ExclusiveMinimum && schema.Minimum is null)
        {
            errors.Add($"{path}.exclusiveMinimum: requires minimum.");
        }

        if (schema.ExclusiveMaximum && schema.Maximum is null)
        {
            errors.Add($"{path}.exclusiveMaximum: requires maximum.");
        }

        if (schema.Type != SchemaType.String && (schema.MinLength is not null || schema.MaxLength is not null))
        {
            errors.Add($"{path}: minLength/maxLength are only valid for string schemas.");
        }

        if (schema.Type != SchemaType.Array && (schema.MinItems is not null || schema.MaxItems is not null))
        {
            errors.Add($"{path}: minItems/maxItems are only valid for array schemas.");
        }

        CheckLengthBounds(schema.MinLength, schema.MaxLength, "minLength", "maxLength", path, errors);
        CheckLengthBounds(schema.MinItems, schema.MaxItems, "minItems", "maxItems", path, errors);
        return errors;
    }

    private static void ValidateObject(JsonElement value, ValueSchema schema, string path, List<string> errors)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{path}: expected object.");
            return;
        }

        if (schema.Required is not null)
        {
            foreach (var required in schema.Required)
            {
                if (!value.TryGetProperty(required, out _))
                {
                    errors.Add($"{path}: required property '{required}' is missing.");
                }
            }
        }

        if (schema.Properties is null)
        {
            return;
        }

        foreach (var property in value.EnumerateObject())
        {
            if (!schema.Properties.TryGetValue(property.Name, out var propertySchema))
            {
                errors.Add($"{path}: unknown property '{property.Name}'.");
                continue;
            }

            errors.AddRange(ValidateValue(property.Value, propertySchema, $"{path}.{property.Name}"));
        }
    }

    private static void ValidateArray(JsonElement value, ValueSchema schema, string path, List<string> errors)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}: expected array.");
            return;
        }

        var items = value.EnumerateArray().ToArray();
        CheckLength(items.Length, schema.MinItems, schema.MaxItems, path, errors);
        if (schema.Items is null)
        {
            errors.Add($"{path}.items: array item schema is required.");
            return;
        }

        for (var index = 0; index < items.Length; index++)
        {
            errors.AddRange(ValidateValue(items[index], schema.Items, $"{path}[{index}]"));
        }
    }

    private static void RequireKind(
        JsonElement value,
        JsonValueKind first,
        JsonValueKind second,
        SchemaType type,
        string path,
        List<string> errors)
    {
        if (value.ValueKind != first && value.ValueKind != second)
        {
            errors.Add($"{path}: expected {type}.");
        }
    }

    private static void CheckNumberRange(double value, ValueSchema schema, string path, List<string> errors)
    {
        if (schema.Minimum is { } minimum &&
            (schema.ExclusiveMinimum ? value <= minimum : value < minimum))
        {
            errors.Add($"{path}: value must be {(schema.ExclusiveMinimum ? ">" : ">=")} {minimum}.");
        }

        if (schema.Maximum is { } maximum &&
            (schema.ExclusiveMaximum ? value >= maximum : value > maximum))
        {
            errors.Add($"{path}: value must be {(schema.ExclusiveMaximum ? "<" : "<=")} {maximum}.");
        }
    }

    private static void CheckLength(int value, int? minimum, int? maximum, string path, List<string> errors)
    {
        if (minimum is { } min && value < min)
        {
            errors.Add($"{path}: length/count must be >= {min}.");
        }

        if (maximum is { } max && value > max)
        {
            errors.Add($"{path}: length/count must be <= {max}.");
        }
    }

    private static void CheckLengthBounds(
        int? minimum,
        int? maximum,
        string minimumName,
        string maximumName,
        string path,
        List<string> errors)
    {
        if (minimum < 0 || maximum < 0)
        {
            errors.Add($"{path}: {minimumName}/{maximumName} must be >= 0.");
        }

        if (minimum is not null && maximum is not null && minimum > maximum)
        {
            errors.Add($"{path}: {minimumName} must be <= {maximumName}.");
        }
    }

    private static string Canonical(JsonElement value) => JsonSerializer.Serialize(value);
}
