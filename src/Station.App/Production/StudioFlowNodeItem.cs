using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Station.Flow.Contracts;

namespace Station.App.Production;

public sealed partial class StudioFlowNodeItem : ObservableObject
{
    private readonly FlowNode _source;

    public StudioFlowNodeItem(FlowNode source, int index)
    {
        _source = source;
        NodeId = source.NodeId;
        Kind = source.Kind;
        DeviceAlias = source.DeviceAlias ?? string.Empty;
        ActionId = source.ActionId ?? string.Empty;
        NextNodeId = source.NextNodeId ?? string.Empty;
        DependsOnText = string.Join(",", source.Dependencies);
        BranchNodeIdsText = string.Join(",", source.Branches);
        ResourceKey = source.ResourceKey ?? string.Empty;
        DurationMs = source.DurationMs;
        InputJson = source.Input?.GetRawText() ?? string.Empty;
        X = 20 + index % 3 * 190;
        Y = 20 + index / 3 * 105;
    }

    [ObservableProperty] private string _nodeId = string.Empty;
    [ObservableProperty] private FlowNodeKind _kind;
    [ObservableProperty] private string _deviceAlias = string.Empty;
    [ObservableProperty] private string _actionId = string.Empty;
    [ObservableProperty] private string _nextNodeId = string.Empty;
    [ObservableProperty] private string _dependsOnText = string.Empty;
    [ObservableProperty] private string _branchNodeIdsText = string.Empty;
    [ObservableProperty] private string _resourceKey = string.Empty;
    [ObservableProperty] private int? _durationMs;
    [ObservableProperty] private string _inputJson = string.Empty;

    public int X { get; }
    public int Y { get; }
    public string CanvasText => $"{NodeId}  |  {Kind}\n{DeviceAlias} {ActionId}\nNext: {NextNodeId}";

    public FlowNode ToFlowNode()
    {
        JsonElement? input = null;
        if (!string.IsNullOrWhiteSpace(InputJson))
        {
            input = JsonDocument.Parse(InputJson).RootElement.Clone();
        }

        return _source with
        {
            NodeId = NodeId,
            Kind = Kind,
            DeviceAlias = string.IsNullOrWhiteSpace(DeviceAlias) ? null : DeviceAlias,
            ActionId = string.IsNullOrWhiteSpace(ActionId) ? null : ActionId,
            NextNodeId = string.IsNullOrWhiteSpace(NextNodeId) ? null : NextNodeId,
            DependsOn = Split(DependsOnText),
            BranchNodeIds = Split(BranchNodeIdsText),
            ResourceKey = string.IsNullOrWhiteSpace(ResourceKey) ? null : ResourceKey,
            DurationMs = DurationMs,
            Input = input
        };
    }

    private static IReadOnlyList<string> Split(string value) => value
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToArray();
}
