using System.Text.Json;
using System.Text.Json.Serialization;

namespace Device.Plugin.Contracts;

public enum SchemaType
{
    Null,
    Boolean,
    Integer,
    Number,
    String,
    Object,
    Array
}

public sealed record ValueSchema(
    [property: JsonRequired] SchemaType Type,
    IReadOnlyDictionary<string, ValueSchema>? Properties = null,
    IReadOnlyList<string>? Required = null,
    ValueSchema? Items = null,
    IReadOnlyList<JsonElement>? EnumValues = null,
    double? Minimum = null,
    double? Maximum = null,
    bool ExclusiveMinimum = false,
    bool ExclusiveMaximum = false,
    int? MinLength = null,
    int? MaxLength = null,
    int? MinItems = null,
    int? MaxItems = null,
    string? Unit = null,
    bool Nullable = false);
