using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Device.Contracts.Tags;
using Device.Plugin.Contracts;

namespace Station.App.ViewModels;

public sealed record PluginDriverOption(string DriverId, string DriverVersion, string DisplayName)
{
    public string DisplayText => $"{DisplayName}  |  {DriverId}@{DriverVersion}";
}

public sealed record PluginActionItem(ActionDescriptor Descriptor)
{
    public string DisplayName => $"{Descriptor.DisplayName} ({Descriptor.Id})";
}

public sealed record PluginEventItem(EventDescriptor Descriptor)
{
    public string DisplayName => $"{Descriptor.DisplayName} ({Descriptor.Id})";
}

public sealed record PluginExecutionItem(
    string Operation,
    string Status,
    string Completion,
    double DurationMs,
    string Output,
    string? Error,
    DateTimeOffset Timestamp)
{
    public string DisplayText => $"{Timestamp:HH:mm:ss}  {Operation}  |  {Status}  |  {DurationMs:F0} ms";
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
    public string QualityText => Quality.ToString();
    public ObservableCollection<double> Samples { get; } = new();

    [ObservableProperty]
    private string _valueText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityText))]
    private TagQuality _quality = TagQuality.Unknown;

    public void AddSample(double value)
    {
        Samples.Add(value);
        while (Samples.Count > 60)
        {
            Samples.RemoveAt(0);
        }
    }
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

    public event Action? Changed;

    public string Name { get; }
    public ValueSchema Schema { get; }
    public bool Required { get; }
    public IReadOnlyList<string> Options { get; }
    public bool IsEnum => Options.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);
    public string TypeText => Required ? $"{Schema.Type} *" : Schema.Type.ToString();
    public string UnitText => Schema.Unit is null ? string.Empty : $"({Schema.Unit})";

    [ObservableProperty]
    private string _value;

    [ObservableProperty]
    private bool _include;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorText = string.Empty;

    partial void OnValueChanged(string value) => Changed?.Invoke();
    partial void OnIncludeChanged(bool value) => Changed?.Invoke();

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
