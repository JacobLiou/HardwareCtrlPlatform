using System.Text.Json;
using Device.Plugin.Contracts;

namespace Station.Flow.Contracts;

public static class FlowContractValidator
{
    public static IReadOnlyList<string> ValidateFlow(FlowDefinition flow, StationBundle? bundle = null)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var errors = new List<string>();
        if (!FlowContractVersion.IsSupported(flow.SchemaVersion))
        {
            errors.Add($"Unsupported Flow schema version '{flow.SchemaVersion}'.");
        }

        if (string.IsNullOrWhiteSpace(flow.FlowId) || string.IsNullOrWhiteSpace(flow.Version))
        {
            errors.Add("FlowId and Version are required.");
        }

        var nodes = flow.Nodes ?? [];
        if (nodes.Count == 0)
        {
            errors.Add("Flow must contain at least one node.");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.NodeId))
            {
                errors.Add("Every node requires a NodeId.");
                continue;
            }

            if (!ids.Add(node.NodeId))
            {
                errors.Add($"Duplicate NodeId '{node.NodeId}'.");
            }
        }

        foreach (var node in nodes)
        {
            ValidateNode(node, ids, bundle, flow, errors);
        }

        if (!ids.Contains(flow.EntryNodeId))
        {
            errors.Add($"Entry node '{flow.EntryNodeId}' does not exist.");
        }
        else
        {
            var outgoing = nodes.ToDictionary(
                node => node.NodeId,
                node => References(node).ToList(),
                StringComparer.OrdinalIgnoreCase);
            foreach (var node in nodes)
            {
                foreach (var reference in References(node))
                {
                    if (!ids.Contains(reference))
                    {
                        errors.Add($"Node '{node.NodeId}' references missing node '{reference}'.");
                    }
                }

                foreach (var dependency in node.Dependencies)
                {
                    if (!ids.Contains(dependency))
                    {
                        errors.Add($"Node '{node.NodeId}' references missing dependency '{dependency}'.");
                    }
                    else
                    {
                        outgoing[dependency].Add(node.NodeId);
                    }
                }
            }

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Visit(flow.EntryNodeId, outgoing, visited, stack, errors);
            if (visited.Count != ids.Count)
            {
                errors.Add("Flow contains unreachable nodes.");
            }
        }

        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<string> ValidateBundle(StationBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var errors = new List<string>();
        if (!FlowContractVersion.IsSupported(bundle.SchemaVersion))
        {
            errors.Add($"Unsupported Station Bundle schema version '{bundle.SchemaVersion}'.");
        }

        if (string.IsNullOrWhiteSpace(bundle.StationId) || string.IsNullOrWhiteSpace(bundle.Version) ||
            string.IsNullOrWhiteSpace(bundle.DisplayName))
        {
            errors.Add("StationId, Version and DisplayName are required.");
        }

        if (Path.IsPathRooted(bundle.PackageRoot) || bundle.PackageRoot.Split('/', '\\').Contains(".."))
        {
            errors.Add("PackageRoot must be a relative path without '..' traversal.");
        }

        var locks = bundle.DriverPackages ?? [];
        var lockKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in locks)
        {
            if (string.IsNullOrWhiteSpace(package.DriverId) || string.IsNullOrWhiteSpace(package.DriverVersion) ||
                string.IsNullOrWhiteSpace(package.ContractVersion))
            {
                errors.Add("Every driver package requires DriverId, DriverVersion and ContractVersion.");
            }

            if (!lockKeys.Add($"{package.DriverId}@{package.DriverVersion}"))
            {
                errors.Add($"Duplicate driver package lock '{package.DriverId}@{package.DriverVersion}'.");
            }

            if (package.ManifestSha256.Length != 64 || package.ManifestSha256.Any(character => !Uri.IsHexDigit(character)))
            {
                errors.Add($"Driver '{package.DriverId}' requires a 64-character hexadecimal ManifestSha256.");
            }
        }

        if (locks.Count == 0)
        {
            errors.Add("Station Bundle must contain at least one driver package lock.");
        }

        var instances = bundle.Instances ?? [];
        var instanceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var instance in instances)
        {
            if (string.IsNullOrWhiteSpace(instance.InstanceId) || string.IsNullOrWhiteSpace(instance.DriverId) ||
                string.IsNullOrWhiteSpace(instance.DriverVersion))
            {
                errors.Add("Every instance requires InstanceId, DriverId and DriverVersion.");
            }

            if (!instanceIds.Add(instance.InstanceId))
            {
                errors.Add($"Duplicate DeviceInstanceId '{instance.InstanceId}'.");
            }

            if (locks.All(package => package.DriverId != instance.DriverId || package.DriverVersion != instance.DriverVersion))
            {
                errors.Add($"Instance '{instance.InstanceId}' does not match a driver package lock.");
            }

            var secretParameterNames = instance.SecretParameters ?? [];
            foreach (var pair in instance.ConnectionValues ?? new Dictionary<string, JsonElement?>())
            {
                if (secretParameterNames.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"Instance '{instance.InstanceId}' contains plaintext secret parameter '{pair.Key}'.");
                }
            }

            foreach (var pair in instance.SecretReferences ?? new Dictionary<string, string>())
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
                {
                    errors.Add($"Instance '{instance.InstanceId}' contains an empty SecretRef.");
                }
            }
        }

        if (instances.Count == 0)
        {
            errors.Add("Station Bundle must contain at least one device instance.");
        }

        var aliases = bundle.AliasBindings;
        var aliasNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var alias in aliases)
        {
            if (string.IsNullOrWhiteSpace(alias.Alias) || string.IsNullOrWhiteSpace(alias.DeviceInstanceId))
            {
                errors.Add("Every alias requires Alias and DeviceInstanceId.");
            }

            if (!aliasNames.Add(alias.Alias))
            {
                errors.Add($"Duplicate Device Alias '{alias.Alias}'.");
            }

            if (!instanceIds.Contains(alias.DeviceInstanceId))
            {
                errors.Add($"Alias '{alias.Alias}' references unknown instance '{alias.DeviceInstanceId}'.");
            }
        }

        var tags = bundle.TagDefinitions;
        var tagIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            if (string.IsNullOrWhiteSpace(tag.TagId) || string.IsNullOrWhiteSpace(tag.PropertyId))
            {
                errors.Add("Every tag requires TagId and PropertyId.");
            }

            if (!tagIds.Add(tag.TagId))
            {
                errors.Add($"Duplicate TagId '{tag.TagId}'.");
            }

            if (tag.PeriodMs <= 0 || tag.StaleAfterMs <= 0)
            {
                errors.Add($"Tag '{tag.TagId}' periods must be positive.");
            }
        }

        var recipes = bundle.RecipeDefinitions;
        var recipeKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var recipe in recipes)
        {
            if (string.IsNullOrWhiteSpace(recipe.RecipeId) || string.IsNullOrWhiteSpace(recipe.Version))
            {
                errors.Add("Every recipe requires RecipeId and Version.");
            }

            if (!recipeKeys.Add($"{recipe.RecipeId}@{recipe.Version}"))
            {
                errors.Add($"Duplicate Recipe '{recipe.RecipeId}@{recipe.Version}'.");
            }

            foreach (var parameter in recipe.Parameters ?? new Dictionary<string, ValueSchema>())
            {
                if (string.IsNullOrWhiteSpace(parameter.Key) || !Enum.IsDefined(parameter.Value.Type))
                {
                    errors.Add($"Recipe '{recipe.RecipeId}' contains an invalid parameter schema.");
                }
            }

            foreach (var pair in recipe.Defaults ?? new Dictionary<string, JsonElement?>())
            {
                if (recipe.Parameters is null || !recipe.Parameters.ContainsKey(pair.Key))
                {
                    errors.Add($"Recipe '{recipe.RecipeId}' has a default for unknown parameter '{pair.Key}'.");
                }
            }
        }

        var alarms = bundle.AlarmDefinitions;
        var alarmIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var alarm in alarms)
        {
            if (string.IsNullOrWhiteSpace(alarm.AlarmId) || string.IsNullOrWhiteSpace(alarm.SourceTagId))
            {
                errors.Add("Every alarm requires AlarmId and SourceTagId.");
            }

            if (!alarmIds.Add(alarm.AlarmId))
            {
                errors.Add($"Duplicate AlarmId '{alarm.AlarmId}'.");
            }

            if (tags.Count > 0 && !tagIds.Contains(alarm.SourceTagId))
            {
                errors.Add($"Alarm '{alarm.AlarmId}' references unknown tag '{alarm.SourceTagId}'.");
            }

            if (alarm.Comparator == AlarmRuleComparator.Above && alarm.High is null ||
                alarm.Comparator == AlarmRuleComparator.Below && alarm.Low is null ||
                alarm.Comparator == AlarmRuleComparator.Outside && (alarm.Low is null || alarm.High is null))
            {
                errors.Add($"Alarm '{alarm.AlarmId}' is missing its comparator threshold.");
            }
        }

        var views = bundle.ViewDefinitions;
        var viewIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in views)
        {
            if (string.IsNullOrWhiteSpace(view.ViewId) || string.IsNullOrWhiteSpace(view.Kind) || string.IsNullOrWhiteSpace(view.Title))
            {
                errors.Add("Every view requires ViewId, Kind and Title.");
            }

            if (!viewIds.Add(view.ViewId))
            {
                errors.Add($"Duplicate ViewId '{view.ViewId}'.");
            }
        }

        var secrets = bundle.SecretDefinitions;
        var secretNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var secret in secrets)
        {
            if (string.IsNullOrWhiteSpace(secret.Name) || string.IsNullOrWhiteSpace(secret.Provider) ||
                string.IsNullOrWhiteSpace(secret.Reference))
            {
                errors.Add("Every SecretRef requires Name, Provider and Reference.");
            }

            if (!secretNames.Add(secret.Name))
            {
                errors.Add($"Duplicate SecretRef name '{secret.Name}'.");
            }
        }

        var flowKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var flow in bundle.Flows ?? [])
        {
            if (!flowKeys.Add($"{flow.FlowId}@{flow.Version}"))
            {
                errors.Add($"Duplicate Flow '{flow.FlowId}@{flow.Version}'.");
            }

            errors.AddRange(ValidateFlow(flow, bundle));
        }

        if ((bundle.Flows ?? []).Count == 0)
        {
            errors.Add("Station Bundle must contain at least one Flow.");
        }

        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static void ValidateNode(
        FlowNode node,
        HashSet<string> ids,
        StationBundle? bundle,
        FlowDefinition parentFlow,
        List<string> errors)
    {
        if (!Enum.IsDefined(node.Kind))
        {
            errors.Add($"Node '{node.NodeId}' has an unsupported Kind.");
        }

        if (node.TimeoutMs <= 0)
        {
            errors.Add($"Node '{node.NodeId}' TimeoutMs must be positive.");
        }

        switch (node.Kind)
        {
            case FlowNodeKind.Action:
                if (string.IsNullOrWhiteSpace(node.DeviceAlias) || string.IsNullOrWhiteSpace(node.ActionId))
                {
                    errors.Add($"Action node '{node.NodeId}' requires DeviceAlias and ActionId.");
                }
                else if (bundle is not null && bundle.AliasBindings.All(alias => alias.Alias != node.DeviceAlias))
                {
                    errors.Add($"Action node '{node.NodeId}' references unknown Alias '{node.DeviceAlias}'.");
                }
                break;
            case FlowNodeKind.Data:
                if (node.Operation is null || !Enum.IsDefined(node.Operation.Value))
                {
                    errors.Add($"Data node '{node.NodeId}' requires a supported Operation.");
                }

                if (node.Bindings.Count == 0 && node.Input is null || node.Outputs.Count == 0)
                {
                    errors.Add($"Data node '{node.NodeId}' requires input and output bindings.");
                }
                break;
            case FlowNodeKind.Condition:
                if (node.Condition is null)
                {
                    errors.Add($"Condition node '{node.NodeId}' requires Condition.");
                }
                else
                {
                    ValidateBinding(node.Condition.Left, ids, bundle, errors);
                    if (node.Condition.Right is not null)
                    {
                        ValidateBinding(node.Condition.Right, ids, bundle, errors);
                    }
                    else if (node.Condition.Operator is not (FlowConditionOperator.IsTrue or FlowConditionOperator.IsFalse or FlowConditionOperator.IsNull or FlowConditionOperator.NotNull))
                    {
                        errors.Add($"Condition node '{node.NodeId}' requires a right operand.");
                    }
                }

                if (string.IsNullOrWhiteSpace(node.TrueNextNodeId) || string.IsNullOrWhiteSpace(node.FalseNextNodeId))
                {
                    errors.Add($"Condition node '{node.NodeId}' requires both true and false next nodes.");
                }
                break;
            case FlowNodeKind.Wait:
                if (node.DurationMs is not > 0)
                {
                    errors.Add($"Wait node '{node.NodeId}' requires a positive DurationMs.");
                }
                break;
            case FlowNodeKind.Parallel:
                if (node.Dependencies.Count < 2 && node.Branches.Count < 2)
                {
                    errors.Add($"Parallel node '{node.NodeId}' requires at least two DependsOn references or BranchNodeIds.");
                }

                if (node.Branches.Distinct(StringComparer.OrdinalIgnoreCase).Count() != node.Branches.Count)
                {
                    errors.Add($"Parallel node '{node.NodeId}' contains duplicate BranchNodeIds.");
                }
                break;
            case FlowNodeKind.Interlock:
                if (string.IsNullOrWhiteSpace(node.ResourceKey))
                {
                    errors.Add($"Interlock node '{node.NodeId}' requires ResourceKey.");
                }
                break;
            case FlowNodeKind.SubFlow:
                if (string.IsNullOrWhiteSpace(node.FlowId) || string.IsNullOrWhiteSpace(node.FlowVersion))
                {
                    errors.Add($"SubFlow node '{node.NodeId}' requires FlowId and FlowVersion.");
                }
                else if (node.FlowId == parentFlow.FlowId && node.FlowVersion == parentFlow.Version)
                {
                    errors.Add($"SubFlow node '{node.NodeId}' cannot reference its own Flow.");
                }
                else if (bundle is not null && bundle.Flows.All(flow => flow.FlowId != node.FlowId || flow.Version != node.FlowVersion))
                {
                    errors.Add($"SubFlow node '{node.NodeId}' references missing Flow '{node.FlowId}@{node.FlowVersion}'.");
                }
                break;
        }

        if (node.Kind == FlowNodeKind.End && !string.IsNullOrWhiteSpace(node.NextNodeId))
        {
            errors.Add($"End node '{node.NodeId}' cannot have NextNodeId.");
        }

        if (node.Compensation is not null)
        {
            if (string.IsNullOrWhiteSpace(node.Compensation.DeviceAlias) || string.IsNullOrWhiteSpace(node.Compensation.ActionId))
            {
                errors.Add($"Compensation node '{node.NodeId}' requires DeviceAlias and ActionId.");
            }
            else if (bundle is not null && bundle.AliasBindings.All(alias => alias.Alias != node.Compensation.DeviceAlias))
            {
                errors.Add($"Compensation node '{node.NodeId}' references unknown Alias '{node.Compensation.DeviceAlias}'.");
            }

            if (node.Compensation.TimeoutMs <= 0)
            {
                errors.Add($"Compensation node '{node.NodeId}' TimeoutMs must be positive.");
            }
        }

        foreach (var binding in node.Bindings)
        {
            ValidateBinding(binding, ids, bundle, errors);
        }

        foreach (var pair in node.Outputs)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
            {
                errors.Add($"Node '{node.NodeId}' has an empty output binding.");
            }
        }
    }

    private static void ValidateBinding(FlowBinding binding, HashSet<string> ids, StationBundle? bundle, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(binding.TargetPath))
        {
            errors.Add("Binding TargetPath is required.");
        }

        if (binding.Schema is not null && !Enum.IsDefined(binding.Schema.Type))
        {
            errors.Add($"Binding '{binding.TargetPath}' has an unsupported schema type.");
        }

        if (!Enum.IsDefined(binding.Conversion))
        {
            errors.Add($"Binding '{binding.TargetPath}' has an unsupported conversion.");
        }

        switch (binding.Source)
        {
            case FlowBindingSource.Literal:
                if (binding.Value is null)
                {
                    errors.Add($"Literal binding '{binding.TargetPath}' requires Value.");
                }
                break;
            case FlowBindingSource.Recipe:
                if (string.IsNullOrWhiteSpace(binding.SourcePath))
                {
                    errors.Add($"Recipe binding '{binding.TargetPath}' requires SourcePath.");
                }
                else if (bundle is not null && bundle.RecipeDefinitions.All(recipe => !recipe.Parameters.ContainsKey(binding.SourcePath)))
                {
                    errors.Add($"Recipe binding '{binding.TargetPath}' references unknown parameter '{binding.SourcePath}'.");
                }
                break;
            case FlowBindingSource.Tag:
                if (string.IsNullOrWhiteSpace(binding.SourcePath))
                {
                    errors.Add($"Tag binding '{binding.TargetPath}' requires SourcePath.");
                }
                else if (bundle is not null && bundle.TagDefinitions.All(tag => tag.TagId != binding.SourcePath))
                {
                    errors.Add($"Tag binding '{binding.TargetPath}' references unknown Tag '{binding.SourcePath}'.");
                }
                break;
            case FlowBindingSource.Event:
            case FlowBindingSource.Context:
                if (string.IsNullOrWhiteSpace(binding.SourcePath))
                {
                    errors.Add($"{binding.Source} binding '{binding.TargetPath}' requires SourcePath.");
                }
                break;
            case FlowBindingSource.NodeOutput:
                if (string.IsNullOrWhiteSpace(binding.SourceNodeId) || string.IsNullOrWhiteSpace(binding.SourcePath))
                {
                    errors.Add($"NodeOutput binding '{binding.TargetPath}' requires SourceNodeId and SourcePath.");
                }
                else if (!ids.Contains(binding.SourceNodeId))
                {
                    errors.Add($"NodeOutput binding '{binding.TargetPath}' references unknown node '{binding.SourceNodeId}'.");
                }
                break;
            case FlowBindingSource.SecretRef:
                if (string.IsNullOrWhiteSpace(binding.SourcePath) || binding.Value is not null)
                {
                    errors.Add($"SecretRef binding '{binding.TargetPath}' requires SourcePath and cannot contain a literal secret.");
                }
                else if (bundle is not null && bundle.SecretDefinitions.All(secret => secret.Name != binding.SourcePath))
                {
                    errors.Add($"SecretRef binding '{binding.TargetPath}' references unknown SecretRef '{binding.SourcePath}'.");
                }
                break;
            default:
                errors.Add($"Binding '{binding.TargetPath}' has an unsupported source.");
                break;
        }
    }

    private static void Visit(
        string nodeId,
        IReadOnlyDictionary<string, List<string>> outgoing,
        HashSet<string> visited,
        HashSet<string> stack,
        List<string> errors)
    {
        if (!stack.Add(nodeId))
        {
            errors.Add($"Flow contains an illegal cycle at node '{nodeId}'.");
            return;
        }

        if (!visited.Add(nodeId))
        {
            stack.Remove(nodeId);
            return;
        }

        if (!outgoing.TryGetValue(nodeId, out var references))
        {
            stack.Remove(nodeId);
            return;
        }

        foreach (var reference in references)
        {
            if (outgoing.ContainsKey(reference))
            {
                Visit(reference, outgoing, visited, stack, errors);
            }
        }

        stack.Remove(nodeId);
    }

    private static IEnumerable<string> References(FlowNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.NextNodeId))
        {
            yield return node.NextNodeId;
        }

        if (!string.IsNullOrWhiteSpace(node.TrueNextNodeId))
        {
            yield return node.TrueNextNodeId;
        }

        if (!string.IsNullOrWhiteSpace(node.FalseNextNodeId))
        {
            yield return node.FalseNextNodeId;
        }

        foreach (var branch in node.Branches)
        {
            yield return branch;
        }
    }
}
