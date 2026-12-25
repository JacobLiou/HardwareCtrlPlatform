using System.Text.Json;
using System.Text.Json.Serialization;

namespace Station.Flow.Contracts;

public static class FlowContractVersion
{
    public const string Current = "0.1";

    public static bool IsSupported(string? version) => version == Current;
}

public static class FlowJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}

public sealed class FlowContractValidationException : Exception
{
    public FlowContractValidationException(IEnumerable<string> errors)
        : base("Station Bundle contract validation failed: " + string.Join("; ", errors))
    {
        Errors = errors.ToArray();
    }

    public IReadOnlyList<string> Errors { get; }
}
