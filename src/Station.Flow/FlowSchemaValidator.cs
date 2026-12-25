using System.Globalization;
using System.Text.Json;
using Device.Plugin.Contracts;

namespace Station.Flow;

public static class FlowSchemaValidator
{
    public static IReadOnlyList<string> Validate(
        JsonElement? value,
        ValueSchema schema,
        string path,
        bool enforceRequired = true)
    {
        var errors = new List<string>();
        if (value is null || value.Value.ValueKind == JsonValueKind.Null)
        {
            if (schema.Type != SchemaType.Null && !schema.Nullable)
            {
                errors.Add($"{path} must not be null.");
            }

            return errors;
        }

        if (!MatchesType(value.Value, schema.Type))
        {
            errors.Add($"{path} must be {schema.Type}, but was {value.Value.ValueKind}.");
            return errors;
        }

        if (schema.EnumValues is { Count: > 0 } enumValues &&
            enumValues.All(option => option.ToString() != value.Value.ToString()))
        {
            errors.Add($"{path} is not one of the declared enum values.");
        }

        if (value.Value.ValueKind is JsonValueKind.Number)
        {
            var number = value.Value.GetDouble();
            if (!double.IsFinite(number))
            {
                errors.Add($"{path} must be a finite number.");
            }

            if (schema.Minimum is { } minimum && (schema.ExclusiveMinimum ? number <= minimum : number < minimum))
            {
                errors.Add($"{path} must be {(schema.ExclusiveMinimum ? ">" : ">=")} {minimum.ToString(CultureInfo.InvariantCulture)}.");
            }

            if (schema.Maximum is { } maximum && (schema.ExclusiveMaximum ? number >= maximum : number > maximum))
            {
                errors.Add($"{path} must be {(schema.ExclusiveMaximum ? "<" : "<=")} {maximum.ToString(CultureInfo.InvariantCulture)}.");
            }
        }

        if (value.Value.ValueKind == JsonValueKind.String)
        {
            var length = value.Value.GetString()?.Length ?? 0;
            if (schema.MinLength is { } minLength && length < minLength)
            {
                errors.Add($"{path} must have at least {minLength} characters.");
            }

            if (schema.MaxLength is { } maxLength && length > maxLength)
            {
                errors.Add($"{path} must have at most {maxLength} characters.");
            }
        }

        if (value.Value.ValueKind == JsonValueKind.Array)
        {
            var count = value.Value.GetArrayLength();
            if (schema.MinItems is { } minItems && count < minItems)
            {
                errors.Add($"{path} must contain at least {minItems} items.");
            }

            if (schema.MaxItems is { } maxItems && count > maxItems)
            {
                errors.Add($"{path} must contain at most {maxItems} items.");
            }

            if (schema.Items is not null)
            {
                var index = 0;
                foreach (var item in value.Value.EnumerateArray())
                {
                    errors.AddRange(Validate(item, schema.Items, $"{path}[{index}]", enforceRequired));
                    index++;
                }
            }
        }

        if (value.Value.ValueKind == JsonValueKind.Object && schema.Properties is not null)
        {
            if (enforceRequired)
            {
                foreach (var required in schema.Required ?? [])
                {
                    if (!value.Value.TryGetProperty(required, out _))
                    {
                        errors.Add($"{path}.{required} is required.");
                    }
                }
            }

            foreach (var property in value.Value.EnumerateObject())
            {
                if (!schema.Properties.TryGetValue(property.Name, out var propertySchema))
                {
                    errors.Add($"{path} contains unknown field '{property.Name}'.");
                    continue;
                }

                errors.AddRange(Validate(property.Value, propertySchema, $"{path}.{property.Name}", enforceRequired));
            }
        }

        return errors;
    }

    public static ValueSchema InferSchema(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => new ValueSchema(SchemaType.Null, Nullable: true),
        JsonValueKind.True or JsonValueKind.False => new ValueSchema(SchemaType.Boolean),
        JsonValueKind.Number => value.TryGetInt64(out _) ? new ValueSchema(SchemaType.Integer) : new ValueSchema(SchemaType.Number),
        JsonValueKind.String => new ValueSchema(SchemaType.String),
        JsonValueKind.Array => new ValueSchema(SchemaType.Array),
        _ => new ValueSchema(SchemaType.Object)
    };

    private static bool MatchesType(JsonElement value, SchemaType type) => type switch
    {
        SchemaType.Null => value.ValueKind == JsonValueKind.Null,
        SchemaType.Boolean => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        SchemaType.Integer => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        SchemaType.Number => value.ValueKind == JsonValueKind.Number,
        SchemaType.String => value.ValueKind == JsonValueKind.String,
        SchemaType.Object => value.ValueKind == JsonValueKind.Object,
        SchemaType.Array => value.ValueKind == JsonValueKind.Array,
        _ => false
    };
}
