using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Flow;

public sealed class FlowCompiler
{
    public ExecutionPlan Compile(
        StationBundle bundle,
        string flowId,
        string flowVersion,
        Func<string, string, DriverCapabilityDocument?> resolveDriver)
    {
        var flow = bundle.Flows.FirstOrDefault(item =>
            string.Equals(item.FlowId, flowId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.Version, flowVersion, StringComparison.OrdinalIgnoreCase));
        if (flow is null)
        {
            throw new FlowCompileException([$"Flow '{flowId}@{flowVersion}' was not found in the Station Bundle."]);
        }

        return CompileInternal(bundle, [flow], resolveDriver).Single();
    }

    public IReadOnlyList<ExecutionPlan> CompileAll(
        StationBundle bundle,
        Func<string, string, DriverCapabilityDocument?> resolveDriver)
    {
        return CompileInternal(bundle, bundle.Flows, resolveDriver);
    }

    private static IReadOnlyList<ExecutionPlan> CompileInternal(
        StationBundle bundle,
        IReadOnlyList<FlowDefinition> flows,
        Func<string, string, DriverCapabilityDocument?> resolveDriver)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(resolveDriver);
        var errors = FlowContractValidator.ValidateBundle(bundle).ToList();
        if (errors.Count > 0)
        {
            throw new FlowCompileException(errors);
        }

        var contracts = ResolveContracts(bundle, resolveDriver, errors);
        var aliases = ResolveAliases(bundle, errors);
        var recipes = bundle.RecipeDefinitions.ToDictionary(
            recipe => recipe.RecipeId,
            recipe => new ResolvedRecipe(recipe.RecipeId, recipe.Version, recipe.Parameters, recipe.Defaults ?? new Dictionary<string, JsonElement?>()),
            StringComparer.OrdinalIgnoreCase);
        if (errors.Count > 0)
        {
            throw new FlowCompileException(errors);
        }

        var plans = flows
            .Select(flow => CompileFlow(bundle, flow, contracts, aliases, recipes, errors))
            .Where(plan => plan is not null)
            .Select(plan => plan!)
            .ToArray();
        if (errors.Count > 0)
        {
            throw new FlowCompileException(errors);
        }

        return plans;
    }

    private static Dictionary<string, DriverCapabilityDocument> ResolveContracts(
        StationBundle bundle,
        Func<string, string, DriverCapabilityDocument?> resolveDriver,
        List<string> errors)
    {
        var contracts = new Dictionary<string, DriverCapabilityDocument>(StringComparer.OrdinalIgnoreCase);
        foreach (var instance in bundle.Instances)
        {
            try
            {
                var contract = resolveDriver(instance.DriverId, instance.DriverVersion);
                if (contract is null)
                {
                    errors.Add($"Driver contract '{instance.DriverId}@{instance.DriverVersion}' was not found for instance '{instance.InstanceId}'.");
                    continue;
                }

                if (contract.DriverId != instance.DriverId || contract.DriverVersion != instance.DriverVersion)
                {
                    errors.Add($"Driver contract identity mismatch for instance '{instance.InstanceId}'.");
                }

                var package = bundle.DriverPackages.Single(package => package.DriverId == instance.DriverId && package.DriverVersion == instance.DriverVersion);
                if (contract.ContractVersion != package.ContractVersion)
                {
                    errors.Add($"Driver contract version mismatch for instance '{instance.InstanceId}'.");
                }

                contracts[instance.InstanceId] = contract;
            }
            catch (Exception ex)
            {
                errors.Add($"Driver contract '{instance.DriverId}@{instance.DriverVersion}' could not be loaded: {ex.Message}");
            }
        }

        return contracts;
    }

    private static Dictionary<string, ResolvedDeviceBinding> ResolveAliases(StationBundle bundle, List<string> errors)
    {
        var aliases = new Dictionary<string, ResolvedDeviceBinding>(StringComparer.OrdinalIgnoreCase);
        foreach (var alias in bundle.AliasBindings)
        {
            var instance = bundle.Instances.FirstOrDefault(item => item.InstanceId == alias.DeviceInstanceId);
            if (instance is null)
            {
                errors.Add($"Alias '{alias.Alias}' could not be resolved to instance '{alias.DeviceInstanceId}'.");
                continue;
            }

            var package = bundle.DriverPackages.Single(package => package.DriverId == instance.DriverId && package.DriverVersion == instance.DriverVersion);
            aliases[alias.Alias] = new ResolvedDeviceBinding(
                alias.Alias,
                instance.InstanceId,
                instance.DriverId,
                instance.DriverVersion,
                instance.ResourceKey ?? instance.InstanceId,
                package.ManifestSha256,
                alias.SemanticProfile);
        }

        return aliases;
    }

    private static ExecutionPlan? CompileFlow(
        StationBundle bundle,
        FlowDefinition flow,
        IReadOnlyDictionary<string, DriverCapabilityDocument> contracts,
        IReadOnlyDictionary<string, ResolvedDeviceBinding> aliases,
        IReadOnlyDictionary<string, ResolvedRecipe> recipes,
        List<string> errors)
    {
        var graph = BuildGraph(flow, errors);
        var actionContexts = ResolveActions(flow, contracts, aliases, errors);
        var nodes = new Dictionary<string, ExecutionNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in flow.Nodes)
        {
            actionContexts.TryGetValue(node.NodeId, out var actionContext);
            var bindings = node.Bindings
                .Select(binding => ResolveBinding(binding, node, actionContexts, recipes, bundle, errors, actionContext?.Action))
                .ToArray();
            ResolvedCondition? condition = null;
            if (node.Condition is not null)
            {
                var left = ResolveBinding(node.Condition.Left, node, actionContexts, recipes, bundle, errors);
                var right = node.Condition.Right is null
                    ? null
                    : ResolveBinding(node.Condition.Right, node, actionContexts, recipes, bundle, errors);
                condition = new ResolvedCondition(node.Condition.Operator, left, right);
            }

            if (actionContext is not null)
            {
                ValidateActionInput(node, actionContext.Action, errors);
                ValidateOutputBindings(node, actionContext.Action, errors);
            }

            nodes[node.NodeId] = new ExecutionNode(
                0,
                node.NodeId,
                node.Kind,
                actionContext?.Device,
                actionContext?.Action,
                node.Input,
                bindings,
                new Dictionary<string, string>(node.Outputs, StringComparer.OrdinalIgnoreCase),
                node.NextNodeId,
                node.Dependencies.ToArray(),
                node.TrueNextNodeId,
                node.FalseNextNodeId,
                condition,
                node.Operation,
                node.DurationMs,
                node.TimeoutMs,
                actionContext?.ResourceKey ?? node.ResourceKey,
                node.ContinueOnError,
                node.FlowId,
                node.FlowVersion,
                ResolveCompensation(node, contracts, aliases, recipes, bundle, actionContexts, errors),
                node.Branches.ToArray(),
                ResourceLockDeclared: node.ResourceKey is not null);
        }

        ValidateResourceConflicts(nodes.Values, graph.Outgoing, errors);
        var orderedIds = StableTopologicalSort(flow.Nodes, graph, errors);
        var ordered = orderedIds
            .Select((nodeId, index) => nodes[nodeId] with { Order = index })
            .ToArray();
        var plan = new ExecutionPlan(
            bundle.StationId,
            bundle.Version,
            flow.FlowId,
            flow.Version,
            flow.EntryNodeId,
            ordered,
            new Dictionary<string, ResolvedDeviceBinding>(aliases, StringComparer.OrdinalIgnoreCase),
            bundle.DriverPackages.ToArray(),
            new Dictionary<string, ResolvedRecipe>(recipes, StringComparer.OrdinalIgnoreCase),
            string.Empty);
        return plan with { PlanHash = ComputePlanHash(plan) };
    }

    private static Dictionary<string, ActionContext> ResolveActions(
        FlowDefinition flow,
        IReadOnlyDictionary<string, DriverCapabilityDocument> contracts,
        IReadOnlyDictionary<string, ResolvedDeviceBinding> aliases,
        List<string> errors)
    {
        var contexts = new Dictionary<string, ActionContext>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in flow.Nodes.Where(node => node.Kind == FlowNodeKind.Action))
        {
            if (!aliases.TryGetValue(node.DeviceAlias ?? string.Empty, out var device))
            {
                continue;
            }

            if (!contracts.TryGetValue(device.InstanceId, out var contract))
            {
                continue;
            }

            var action = contract.Actions.FirstOrDefault(candidate => candidate.Id == node.ActionId);
            if (action is null)
            {
                errors.Add($"Action '{node.ActionId}' was not found in '{device.DriverId}@{device.DriverVersion}' for node '{node.NodeId}'.");
                continue;
            }

            var resolved = new ResolvedActionDescriptor(
                action.Id,
                action.SideEffect,
                action.Input,
                action.Output,
                action.SuggestedTimeoutMs,
                action.RetrySafety);
            contexts[node.NodeId] = new ActionContext(
                device,
                resolved,
                node.ResourceKey ?? device.ResourceKey);
        }

        return contexts;
    }

    private static ResolvedCompensation? ResolveCompensation(
        FlowNode node,
        IReadOnlyDictionary<string, DriverCapabilityDocument> contracts,
        IReadOnlyDictionary<string, ResolvedDeviceBinding> aliases,
        IReadOnlyDictionary<string, ResolvedRecipe> recipes,
        StationBundle bundle,
        IReadOnlyDictionary<string, ActionContext> actions,
        List<string> errors)
    {
        var compensation = node.Compensation;
        if (compensation is null)
        {
            return null;
        }

        if (!aliases.TryGetValue(compensation.DeviceAlias, out var device) ||
            !contracts.TryGetValue(device.InstanceId, out var contract))
        {
            errors.Add($"Compensation node '{node.NodeId}' could not resolve device '{compensation.DeviceAlias}'.");
            return null;
        }

        var action = contract.Actions.FirstOrDefault(candidate => candidate.Id == compensation.ActionId);
        if (action is null)
        {
            errors.Add($"Compensation action '{compensation.ActionId}' was not found for node '{node.NodeId}'.");
            return null;
        }

        var resolvedAction = new ResolvedActionDescriptor(
            action.Id,
            action.SideEffect,
            action.Input,
            action.Output,
            action.SuggestedTimeoutMs,
            action.RetrySafety);
        var bindings = (compensation.InputBindings ?? [])
            .Select(binding => ResolveBinding(binding, node, actions, recipes, bundle, errors, resolvedAction))
            .ToArray();
        foreach (var required in action.Input.Required ?? [])
        {
            if (bindings.All(binding => binding.TargetPath.Split('.')[0] != required))
            {
                errors.Add($"Compensation node '{node.NodeId}' is missing required Action input '{required}'.");
            }
        }

        return new ResolvedCompensation(
            device,
            resolvedAction,
            bindings,
            compensation.TimeoutMs,
            compensation.OnFailure,
            compensation.OnCancel,
            compensation.OnUnknown);
    }

    private static ResolvedBinding ResolveBinding(
        FlowBinding binding,
        FlowNode node,
        IReadOnlyDictionary<string, ActionContext> actions,
        IReadOnlyDictionary<string, ResolvedRecipe> recipes,
        StationBundle bundle,
        List<string> errors,
        ResolvedActionDescriptor? action = null)
    {
        var targetSchema = action is null ? binding.Schema : SchemaAtPath(action.Input, binding.TargetPath);
        if (action is not null && targetSchema is null)
        {
            errors.Add($"Node '{node.NodeId}' binding '{binding.TargetPath}' does not exist in Action input schema.");
        }

        var sourceSchema = SourceSchema(binding, actions, recipes, errors);
        ValidateConversion(binding, sourceSchema, targetSchema, node.NodeId, errors);
        if (binding.Value is { } literal && binding.Schema is not null)
        {
            errors.AddRange(FlowSchemaValidator.Validate(literal, binding.Schema, $"node '{node.NodeId}' binding '{binding.TargetPath}'"));
        }

        if (binding.Value is { } value && targetSchema is not null && binding.Conversion == FlowBindingConversion.None)
        {
            errors.AddRange(FlowSchemaValidator.Validate(value, targetSchema, $"node '{node.NodeId}' binding '{binding.TargetPath}'"));
        }

        return new ResolvedBinding(
            binding.TargetPath,
            binding.Source,
            binding.SourceNodeId,
            binding.SourcePath,
            binding.Value,
            binding.DefaultValue,
            binding.Required,
            sourceSchema,
            targetSchema,
            binding.Conversion);
    }

    private static ValueSchema? SourceSchema(
        FlowBinding binding,
        IReadOnlyDictionary<string, ActionContext> actions,
        IReadOnlyDictionary<string, ResolvedRecipe> recipes,
        List<string> errors)
    {
        switch (binding.Source)
        {
            case FlowBindingSource.Literal:
                return binding.Schema ?? (binding.Value is { } value ? FlowSchemaValidator.InferSchema(value) : null);
            case FlowBindingSource.Recipe:
                foreach (var recipe in recipes.Values)
                {
                    if (recipe.Parameters.TryGetValue(binding.SourcePath ?? string.Empty, out var schema))
                    {
                        return schema;
                    }
                }
                return binding.Schema;
            case FlowBindingSource.NodeOutput:
                if (binding.SourceNodeId is not null && actions.TryGetValue(binding.SourceNodeId, out var action))
                {
                    var schema = SchemaAtPath(action.Action.Output, binding.SourcePath);
                    if (schema is null)
                    {
                        errors.Add($"NodeOutput binding '{binding.TargetPath}' references unknown output path '{binding.SourcePath}'.");
                    }
                    return schema;
                }
                return binding.Schema;
            default:
                return binding.Schema;
        }
    }

    private static void ValidateConversion(
        FlowBinding binding,
        ValueSchema? source,
        ValueSchema? target,
        string nodeId,
        List<string> errors)
    {
        if (source is null || target is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(source.Unit) && !string.IsNullOrWhiteSpace(target.Unit) &&
            !string.Equals(source.Unit, target.Unit, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Node '{nodeId}' binding '{binding.TargetPath}' has incompatible units '{source.Unit}' and '{target.Unit}'.");
        }

        var numericSource = source.Type is SchemaType.Integer or SchemaType.Number;
        var numericTarget = target.Type is SchemaType.Integer or SchemaType.Number;
        var compatible = source.Type == target.Type || source.Type == SchemaType.Integer && target.Type == SchemaType.Number;
        if (binding.Conversion == FlowBindingConversion.Json ||
            binding.Conversion == FlowBindingConversion.ToNumber && numericTarget && (numericSource || source.Type == SchemaType.String) ||
            binding.Conversion == FlowBindingConversion.ToString && target.Type == SchemaType.String ||
            binding.Conversion == FlowBindingConversion.ToBoolean && target.Type == SchemaType.Boolean &&
                (source.Type == SchemaType.String || source.Type == SchemaType.Boolean))
        {
            compatible = true;
        }

        if (!compatible)
        {
            errors.Add($"Node '{nodeId}' binding '{binding.TargetPath}' requires an explicit {source.Type}→{target.Type} conversion.");
        }
    }

    private static void ValidateActionInput(FlowNode node, ResolvedActionDescriptor action, List<string> errors)
    {
        if (node.Input is not null)
        {
            errors.AddRange(FlowSchemaValidator.Validate(
                node.Input,
                action.Input,
                $"node '{node.NodeId}' input",
                enforceRequired: node.Bindings.Count == 0));
        }

        var supplied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (node.Input is { ValueKind: JsonValueKind.Object } input)
        {
            foreach (var property in input.EnumerateObject())
            {
                supplied.Add(property.Name);
            }
        }

        foreach (var binding in node.Bindings)
        {
            supplied.Add(binding.TargetPath.Split('.')[0]);
        }

        foreach (var required in action.Input.Required ?? [])
        {
            if (!supplied.Contains(required))
            {
                errors.Add($"Node '{node.NodeId}' is missing required Action input '{required}'.");
            }
        }
    }

    private static void ValidateOutputBindings(FlowNode node, ResolvedActionDescriptor action, List<string> errors)
    {
        foreach (var output in node.Outputs.Keys)
        {
            if (SchemaAtPath(action.Output, output) is null)
            {
                errors.Add($"Node '{node.NodeId}' output binding '{output}' does not exist in Action output schema.");
            }
        }
    }

    private static void ValidateResourceConflicts(
        IEnumerable<ExecutionNode> nodes,
        IReadOnlyDictionary<string, List<string>> outgoing,
        List<string> errors)
    {
        var actions = nodes.Where(node => node.Action is not null && !string.IsNullOrWhiteSpace(node.ResourceKey)).ToArray();
        for (var left = 0; left < actions.Length; left++)
        {
            for (var right = left + 1; right < actions.Length; right++)
            {
                var first = actions[left];
                var second = actions[right];
                if (first.ResourceLockDeclared && second.ResourceLockDeclared ||
                    !string.Equals(first.ResourceKey, second.ResourceKey, StringComparison.OrdinalIgnoreCase) ||
                    CanReach(first.NodeId, second.NodeId, outgoing) ||
                    CanReach(second.NodeId, first.NodeId, outgoing))
                {
                    continue;
                }

                errors.Add($"Resource '{first.ResourceKey}' has an undeclared parallel conflict between '{first.NodeId}' and '{second.NodeId}'.");
            }
        }
    }

    private static bool CanReach(string from, string to, IReadOnlyDictionary<string, List<string>> outgoing)
    {
        if (from == to)
        {
            return true;
        }

        var pending = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        pending.Push(from);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            foreach (var next in outgoing[current])
            {
                if (next == to)
                {
                    return true;
                }

                pending.Push(next);
            }
        }

        return false;
    }

    private static FlowGraph BuildGraph(FlowDefinition flow, List<string> errors)
    {
        var outgoing = flow.Nodes.ToDictionary(
            node => node.NodeId,
            _ => new List<string>(),
            StringComparer.OrdinalIgnoreCase);
        var originalOrder = flow.Nodes.Select((node, index) => (node.NodeId, index))
            .ToDictionary(pair => pair.NodeId, pair => pair.index, StringComparer.OrdinalIgnoreCase);
        void AddEdge(string? from, string? to)
        {
            if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
            {
                return;
            }

            if (!outgoing.TryGetValue(from, out var targets) || !outgoing.ContainsKey(to))
            {
                errors.Add($"Flow edge '{from}' → '{to}' references a missing node.");
                return;
            }

            if (!targets.Contains(to, StringComparer.OrdinalIgnoreCase))
            {
                targets.Add(to);
            }
        }

        foreach (var node in flow.Nodes)
        {
            AddEdge(node.NodeId, node.NextNodeId);
            AddEdge(node.NodeId, node.TrueNextNodeId);
            AddEdge(node.NodeId, node.FalseNextNodeId);
            foreach (var branch in node.Branches)
            {
                AddEdge(node.NodeId, branch);
            }

            foreach (var dependency in node.Dependencies)
            {
                AddEdge(dependency, node.NodeId);
            }
        }

        return new FlowGraph(outgoing, originalOrder);
    }

    private static IReadOnlyList<string> StableTopologicalSort(
        IReadOnlyList<FlowNode> nodes,
        FlowGraph graph,
        List<string> errors)
    {
        var indegree = nodes.ToDictionary(node => node.NodeId, _ => 0, StringComparer.OrdinalIgnoreCase);
        foreach (var targets in graph.Outgoing.Values)
        {
            foreach (var target in targets)
            {
                indegree[target]++;
            }
        }

        var comparer = Comparer<(int Order, string Id)>.Create((left, right) =>
        {
            var order = left.Order.CompareTo(right.Order);
            return order != 0 ? order : StringComparer.OrdinalIgnoreCase.Compare(left.Id, right.Id);
        });
        var available = new SortedSet<(int Order, string Id)>(comparer);
        foreach (var node in nodes.Where(node => indegree[node.NodeId] == 0))
        {
            available.Add((graph.OriginalOrder[node.NodeId], node.NodeId));
        }

        var ordered = new List<string>();
        while (available.Count > 0)
        {
            var current = available.Min;
            available.Remove(current);
            ordered.Add(current.Id);
            foreach (var target in graph.Outgoing[current.Id])
            {
                indegree[target]--;
                if (indegree[target] == 0)
                {
                    available.Add((graph.OriginalOrder[target], target));
                }
            }
        }

        if (ordered.Count != nodes.Count)
        {
            errors.Add("Flow graph could not be topologically sorted because it contains a cycle.");
        }

        return ordered;
    }

    private static ValueSchema? SchemaAtPath(ValueSchema? schema, string? path)
    {
        if (schema is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return schema;
        }

        var current = schema;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Properties is null || !current.Properties.TryGetValue(segment, out var next))
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    private static string ComputePlanHash(ExecutionPlan plan)
    {
        var json = JsonSerializer.Serialize(plan with { PlanHash = string.Empty }, FlowJson.Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
    }

    private sealed record ActionContext(
        ResolvedDeviceBinding Device,
        ResolvedActionDescriptor Action,
        string ResourceKey);

    private sealed record FlowGraph(
        IReadOnlyDictionary<string, List<string>> Outgoing,
        IReadOnlyDictionary<string, int> OriginalOrder);
}
