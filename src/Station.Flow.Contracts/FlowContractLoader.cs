using System.Text.Json;

namespace Station.Flow.Contracts;

public static class FlowContractLoader
{
    public static FlowDefinition LoadFlow(string path)
    {
        var flow = JsonSerializer.Deserialize<FlowDefinition>(File.ReadAllText(path), FlowJson.Options)
            ?? throw new FlowContractValidationException(["Flow definition is empty."]);
        var errors = FlowContractValidator.ValidateFlow(flow);
        if (errors.Count > 0)
        {
            throw new FlowContractValidationException(errors);
        }

        return flow;
    }

    public static StationBundle LoadBundle(string path)
    {
        var bundle = JsonSerializer.Deserialize<StationBundle>(File.ReadAllText(path), FlowJson.Options)
            ?? throw new FlowContractValidationException(["Station Bundle is empty."]);
        var errors = FlowContractValidator.ValidateBundle(bundle);
        if (errors.Count > 0)
        {
            throw new FlowContractValidationException(errors);
        }

        return bundle;
    }

    public static void SaveFlow(string path, FlowDefinition flow)
    {
        var errors = FlowContractValidator.ValidateFlow(flow);
        if (errors.Count > 0)
        {
            throw new FlowContractValidationException(errors);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(flow, FlowJson.Options));
    }

    public static void SaveBundle(string path, StationBundle bundle)
    {
        var errors = FlowContractValidator.ValidateBundle(bundle);
        if (errors.Count > 0)
        {
            throw new FlowContractValidationException(errors);
        }

        File.WriteAllText(path, JsonSerializer.Serialize(bundle, FlowJson.Options));
    }
}
