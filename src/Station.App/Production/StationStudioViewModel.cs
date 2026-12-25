using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Device.Plugin.Contracts;
using Station.Bundle;
using Station.Flow;
using Station.Flow.Contracts;
using Station.Security;

namespace Station.App.Production;

public partial class StationStudioViewModel : ObservableObject
{
    private readonly IStationBundleStore _bundles;
    private readonly ProductionStationViewModel _production;
    private readonly Func<string, string, DriverCapabilityDocument?> _resolveDriver;
    private readonly string _defaultBundlePath;
    private readonly string _actor;
    private readonly IOperationAuthorizer? _authorization;
    private bool _jsonEdited;

    public StationStudioViewModel(
        IStationBundleStore bundles,
        ProductionStationViewModel production,
        Func<string, string, DriverCapabilityDocument?> resolveDriver,
        string defaultBundlePath,
        string actor = "studio",
        IOperationAuthorizer? authorization = null)
    {
        _bundles = bundles;
        _production = production;
        _resolveDriver = resolveDriver;
        _defaultBundlePath = defaultBundlePath;
        _actor = authorization?.CurrentOperator.Subject ?? actor;
        _authorization = authorization;
    }

    [ObservableProperty] private StationBundle? _draft;
    [ObservableProperty] private string _bundleJson = string.Empty;
    [ObservableProperty] private string _validationText = "Not validated";
    [ObservableProperty] private string _compatibilityText = "No release selected";
    [ObservableProperty] private string _statusText = "Draft";
    [ObservableProperty] private string _activeVersionText = "Active: -";
    [ObservableProperty] private StationBundlePublication? _selectedRelease;

    public ObservableCollection<StationBundlePublication> Releases { get; } = new();
    public ObservableCollection<StudioFlowNodeItem> FlowNodes { get; } = new();
    public ObservableCollection<StudioFlowNodeItem> CanvasNodes => FlowNodes;
    public IReadOnlyList<FlowNodeKind> NodeKinds { get; } = Enum.GetValues<FlowNodeKind>();

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        SetDraft(FlowContractLoader.LoadBundle(_defaultBundlePath));
        await RefreshReleasesAsync(cancellationToken);
        await RefreshActiveAsync(cancellationToken);
    }

    [RelayCommand]
    private async Task LoadDefaultAsync() => await InitializeAsync();

    [RelayCommand]
    private void Validate() => ValidateDraft();

    public bool ValidateDraft()
    {
        if (!PrepareDraft())
        {
            return false;
        }

        try
        {
            var errors = FlowContractValidator.ValidateBundle(Draft!);
            if (errors.Count > 0)
            {
                ValidationText = string.Join(Environment.NewLine, errors);
                return false;
            }

            var plans = new FlowCompiler().CompileAll(Draft!, _resolveDriver);
            ValidationText = $"Valid: {plans.Count} plan(s), {Draft!.Flows[0].Nodes.Count} nodes.";
            return true;
        }
        catch (Exception ex)
        {
            ValidationText = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private async Task PublishAsync()
    {
        if (!ValidateDraft())
        {
            return;
        }

        try
        {
            _authorization?.Require(SecurityOperation.PublishBundle, Draft!.StationId);
            var publication = await _bundles.PublishAsync(Draft!, _resolveDriver, _actor);
            await RefreshReleasesAsync();
            SelectedRelease = publication;
            StatusText = $"Published {publication.Version}";
            CompatibilityText = publication.Warnings?.Count > 0
                ? string.Join(Environment.NewLine, publication.Warnings)
                : $"Compatible: {publication.Version}";
            await RefreshActiveAsync();
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ActivateAsync()
    {
        if (SelectedRelease is null)
        {
            return;
        }

        try
        {
            _authorization?.Require(SecurityOperation.ActivateBundle, SelectedRelease.StationId);
            await _bundles.ActivateAsync(SelectedRelease.StationId, SelectedRelease.Version, _actor);
            await _production.ReloadActiveAsync();
            await RefreshActiveAsync();
            StatusText = $"Activated {SelectedRelease.Version}";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task RollbackAsync()
    {
        try
        {
            _authorization?.Require(SecurityOperation.RollbackBundle, "ST-01");
            var version = SelectedRelease?.Version ?? (await _bundles.GetActiveReleaseAsync("ST-01"))?.Version;
            if (version is null)
            {
                return;
            }

            await _bundles.RollbackAsync("ST-01", version, _actor);
            await _production.ReloadActiveAsync();
            await RefreshActiveAsync();
            await RefreshReleasesAsync();
            StatusText = $"Rolled back to {version}";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ShowCompatibilityAsync()
    {
        if (SelectedRelease is null)
        {
            CompatibilityText = ValidationText;
            return;
        }

        try
        {
            var report = await _bundles.GetCompatibilityReportAsync(
                SelectedRelease.StationId,
                SelectedRelease.Version);
            CompatibilityText = $"Compatible={report.Compatible}; Drivers={report.DriverPackages.Count}; Plans={report.PlanHashes.Count}" +
                (report.Warnings?.Count > 0 ? $"{Environment.NewLine}{string.Join(Environment.NewLine, report.Warnings)}" : string.Empty);
        }
        catch (Exception ex)
        {
            CompatibilityText = ex.Message;
        }
    }

    partial void OnBundleJsonChanged(string value) => _jsonEdited = true;

    private bool PrepareDraft()
    {
        if (!_jsonEdited)
        {
            return ApplyStructuredEdits();
        }

        try
        {
            var draft = JsonSerializer.Deserialize<StationBundle>(BundleJson, FlowJson.Options)
                ?? throw new InvalidOperationException("Bundle JSON is empty.");
            SetDraft(draft);
            return true;
        }
        catch (Exception ex)
        {
            ValidationText = ex.Message;
            return false;
        }
    }

    private bool ApplyStructuredEdits()
    {
        if (Draft is null)
        {
            return false;
        }

        if (Draft.Flows is not { Count: > 0 })
        {
            return true;
        }

        try
        {
            var flows = Draft.Flows.ToArray();
            flows[0] = flows[0] with { Nodes = FlowNodes.Select(node => node.ToFlowNode()).ToArray() };
            Draft = Draft with { Flows = flows };
            BundleJson = JsonSerializer.Serialize(Draft, FlowJson.Options);
            _jsonEdited = false;
            return true;
        }
        catch (Exception ex)
        {
            ValidationText = ex.Message;
            return false;
        }
    }

    private void SetDraft(StationBundle draft)
    {
        Draft = draft;
        BundleJson = JsonSerializer.Serialize(draft, FlowJson.Options);
        _jsonEdited = false;
        foreach (var node in FlowNodes)
        {
            node.PropertyChanged -= NodeEdited;
        }

        FlowNodes.Clear();
        var index = 0;
        foreach (var node in draft.Flows is { Count: > 0 } ? draft.Flows[0].Nodes : [])
        {
            var item = new StudioFlowNodeItem(node, index++);
            item.PropertyChanged += NodeEdited;
            FlowNodes.Add(item);
        }
    }

    private void NodeEdited(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        ApplyStructuredEdits();

    private async Task RefreshReleasesAsync(CancellationToken cancellationToken = default)
    {
        Releases.Clear();
        foreach (var release in await _bundles.ListAsync("ST-01", cancellationToken))
        {
            Releases.Add(release);
        }
    }

    private async Task RefreshActiveAsync(CancellationToken cancellationToken = default)
    {
        var active = await _bundles.GetActiveReleaseAsync("ST-01", cancellationToken);
        ActiveVersionText = $"Active: {active?.Version ?? "-"}";
    }
}
