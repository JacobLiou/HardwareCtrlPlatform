using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Device.Plugin.Contracts;

namespace Station.App.ViewModels;

public sealed record PluginActionItem(ActionDescriptor Descriptor)
{
    public string DisplayName => $"{Descriptor.DisplayName} ({Descriptor.Id})";
}

public sealed record PluginEventItem(EventDescriptor Descriptor)
{
    public string DisplayName => $"{Descriptor.DisplayName} ({Descriptor.Id})";
}

public sealed partial class PluginPropertyItem : ObservableObject
{
    public PluginPropertyItem(PropertyDescriptor descriptor)
    {
        Descriptor = descriptor;
    }

    public PropertyDescriptor Descriptor { get; }
    public string DisplayName => $"{Descriptor.DisplayName} ({Descriptor.Id})";
    public string AccessText => Descriptor.Access.ToString();
    public string UnitText => Descriptor.Value.Unit ?? string.Empty;

    [ObservableProperty]
    private string _valueText = string.Empty;
}

public sealed partial class PluginArgumentItem : ObservableObject
{
    public PluginArgumentItem(string name, ValueSchema schema, bool required)
    {
        Name = name;
        Schema = schema;
        Required = required;
        Options = schema.EnumValues?
            .Select(value => value.ToString())
            .ToArray() ?? [];
        Value = Options.FirstOrDefault() ?? DefaultText(schema);
    }

    public string Name { get; }
    public ValueSchema Schema { get; }
    public bool Required { get; }
    public IReadOnlyList<string> Options { get; }
    public bool IsEnum => Options.Count > 0;
    public string TypeText => Required ? $"{Schema.Type} *" : Schema.Type.ToString();
    public string UnitText => Schema.Unit is null ? string.Empty : $"({Schema.Unit})";

    [ObservableProperty]
    private string _value;

    [ObservableProperty]
    private bool _include;

    public JsonElement ToJsonValue()
    {
        if (Schema.Type == SchemaType.String || IsEnum && Schema.Type != SchemaType.Number && Schema.Type != SchemaType.Integer)
        {
            return JsonSerializer.SerializeToElement(Value ?? string.Empty);
        }

        return Schema.Type switch
        {
            SchemaType.Null => JsonSerializer.SerializeToElement<object?>(null),
            SchemaType.Boolean => JsonSerializer.SerializeToElement(bool.Parse(Value)),
            SchemaType.Integer => JsonSerializer.SerializeToElement(long.Parse(Value, CultureInfo.InvariantCulture)),
            SchemaType.Number => JsonSerializer.SerializeToElement(double.Parse(Value, CultureInfo.InvariantCulture)),
            SchemaType.String => JsonSerializer.SerializeToElement(Value ?? string.Empty),
            _ => JsonDocument.Parse(Value).RootElement.Clone()
        };
    }

    private static string DefaultText(ValueSchema schema) => schema.Type switch
    {
        SchemaType.Boolean => "false",
        SchemaType.Integer or SchemaType.Number => "0",
        SchemaType.Object or SchemaType.Array => schema.Type == SchemaType.Object ? "{}" : "[]",
        _ => string.Empty
    };
}
