using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Microsoft.Extensions.Options;
using Station.Alarms;
using Station.App.ViewModels;
using Station.Bundle;
using Station.Flow;
using Station.Flow.Contracts;
using Station.Security;
using Station.Session;
using Station.Workflow;

namespace Station.App.Production;

public partial class ProductionStationViewModel : ObservableObject
{
    private readonly IStationBundleStore _bundles;
    private readonly IProductionDriverEndpoints _drivers;
    private readonly IAlarmEngine? _alarmEngine;
    private readonly ISessionStore _sessionStore;
    private readonly IOptions<SessionOptions> _sessionOptions;
    private readonly Func<string, string, DriverCapabilityDocument?> _resolveDriver;
    private readonly string _defaultBundlePath;
    private readonly SessionHistoryViewModel? _sessionHistory;
    private readonly IOperationAuthorizer? _authorization;
    private readonly ISecretResolver? _secretResolver;
    private readonly string _actor;
    private FlowStationWorkflow? _workflow;
    private SessionRecorder? _recorder;
    private ExecutionPlan? _activePlan;
    private bool _reloadPending;

    public ProductionStationViewModel(
        IStationBundleStore bundles,
        IProductionDriverEndpoints drivers,
        IAlarmEngine? alarmEngine,
        ISessionStore sessionStore,
        IOptions<SessionOptions> sessionOptions,
        Func<string, string, DriverCapabilityDocument?> resolveDriver,
        string defaultBundlePath,
        SessionHistoryViewModel? sessionHistory = null,
        IOperationAuthorizer? authorization = null,
        ISecretResolver? secretResolver = null)
    {
        _bundles = bundles;
        _drivers = drivers;
        _alarmEngine = alarmEngine;
        _sessionStore = sessionStore;
        _sessionOptions = sessionOptions;
        _resolveDriver = resolveDriver;
        _defaultBundlePath = defaultBundlePath;
        _sessionHistory = sessionHistory;
        _authorization = authorization;
        _secretResolver = secretResolver;
        _actor = authorization?.CurrentOperator.Subject ?? "local-operator";
    }

    [ObservableProperty] private string _activeVersionText = "Active: -";
    [ObservableProperty] private string _flowText = "Flow: -";
    [ObservableProperty] private string _stateText = "Idle";
    [ObservableProperty] private string _statusText = "Ready";
    [ObservableProperty] private string _interlockText = string.Empty;
    [ObservableProperty] private string _alarmText = "Active alarms: 0";
    [ObservableProperty] private string _sessionText = "Session: not saved";
    [ObservableProperty] private bool _isRunning;

    public ObservableCollection<FlowNodeTrace> NodeTraces { get; } = new();
    public ObservableCollection<string> RunLog { get; } = new();
    public FlowRunResult? LastRun => _workflow?.LastResult;
    public ExecutionPlan? ActivePlan => _activePlan;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await StationBundleBootstrapper.EnsureActiveAsync(
            _bundles,
            _defaultBundlePath,
            _resolveDriver,
            "studio",
            cancellationToken);
        await ReloadActiveAsync(cancellationToken);
    }

    public async Task ReloadActiveAsync(CancellationToken cancellationToken = default)
    {
        if (IsRunning)
        {
            _reloadPending = true;
            return;
        }

        var active = await _bundles.GetActiveReleaseAsync("ST-01", cancellationToken);
        if (active is null)
        {
            return;
        }

        var bundle = await _bundles.GetActiveAsync("ST-01", cancellationToken);
        if (bundle is null || bundle.Flows.Count == 0)
        {
            return;
        }

        var subPlans = new Dictionary<string, ExecutionPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in bundle.Flows)
        {
            var subPlan = await _bundles.GetExecutionPlanAsync(
                "ST-01",
                active.Version,
                item.FlowId,
                item.Version,
                cancellationToken);
            if (subPlan is not null)
            {
                subPlans[$"{item.FlowId}@{item.Version}"] = subPlan;
            }
        }

        var flow = bundle.Flows[0];
        if (!subPlans.TryGetValue($"{flow.FlowId}@{flow.Version}", out var plan))
        {
            return;
        }

        _activePlan = plan;
        ActiveVersionText = $"Active: {active.Version}";
        FlowText = $"Flow: {plan.FlowId}@{plan.FlowVersion}";
        BuildWorkflow(plan, subPlans, bundle);
        RefreshState();
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (_workflow is null || IsRunning)
        {
            return;
        }

        IsRunning = true;
        InterlockText = string.Empty;
        try
        {
            _authorization?.Require(SecurityOperation.ProductionWrite, _activePlan?.PlanHash);
            await _drivers.EnsureStartedAsync(_activePlan!);
            await _workflow.StartAsync();
            if (_recorder?.LastSave is { } save)
            {
                await save;
            }

            StatusText = _workflow.LastResult?.Status.ToString() ?? "Completed";
            RunLog.Insert(0, $"{DateTimeOffset.Now:HH:mm:ss}  {StatusText}");
        }
        catch (WorkflowStartRejectedException ex)
        {
            InterlockText = ex.Message;
            StatusText = "Start rejected";
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
            RunLog.Insert(0, $"{DateTimeOffset.Now:HH:mm:ss}  {StatusText}");
        }
        finally
        {
            IsRunning = false;
            RefreshState();
            if (_reloadPending)
            {
                _reloadPending = false;
                await ReloadActiveAsync();
            }
        }
    }

    [RelayCommand]
    private async Task AbortAsync()
    {
        if (_workflow is not null)
        {
            await _workflow.AbortAsync();
            RefreshState();
        }
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        if (_workflow is not null)
        {
            await _workflow.ResetAsync();
            StatusText = "Reset";
            RefreshState();
        }
    }

    [RelayCommand]
    private void AcknowledgeAlarms()
    {
        _alarmEngine?.AcknowledgeAll();
        RefreshState();
    }

    [RelayCommand]
    private void ShelveAlarms()
    {
        if (_alarmEngine is not null)
        {
            foreach (var alarm in _alarmEngine.ActiveAlarms)
            {
                _alarmEngine.TryShelve(alarm.AlarmId, TimeSpan.FromMinutes(1));
            }
        }

        RefreshState();
    }

    private void BuildWorkflow(
        ExecutionPlan plan,
        IReadOnlyDictionary<string, ExecutionPlan> subPlans,
        StationBundle bundle)
    {
        var instances = new DeviceInstanceRegistry(_drivers.Catalog);
        foreach (var device in plan.Aliases.Values)
        {
            instances.Register(new DeviceInstanceDefinition(
                device.InstanceId,
                device.DriverId,
                device.DriverVersion,
                ResourceKey: device.ResourceKey));
        }

        var invoker = new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor());
        var runtime = new FlowRuntime(
            invoker,
            _drivers.GetEndpoint,
            (flowId, version) => subPlans.TryGetValue($"{flowId}@{version}", out var subPlan) ? subPlan : null);
        _workflow = new FlowStationWorkflow(
            runtime,
            plan,
            interlocks: _alarmEngine is null ? null : [new NoActiveAlarmsInterlock(_alarmEngine)],
            secretDefinitions: bundle.SecretDefinitions.ToDictionary(secret => secret.Name, StringComparer.OrdinalIgnoreCase),
            secretResolver: _secretResolver,
            actor: _actor);
        _workflow.StateChanged += (_, _) => OnUi(RefreshState);
        _workflow.StepTraceChanged += (_, _) => OnUi(RefreshState);
        _recorder = FlowSessionRecordFactory.CreateRecorder(
            _workflow,
            _sessionStore,
            _sessionOptions,
            plan);
        _recorder.Metadata = _recorder.Metadata with
        {
            OperatorId = _actor,
            RecipeName = bundle.RecipeDefinitions.FirstOrDefault()?.RecipeId,
            RecipeVersion = bundle.RecipeDefinitions.FirstOrDefault()?.Version
        };
        _recorder.SessionSaved += (_, args) => OnUi(() =>
        {
            SessionText = args.Success
                ? $"Session saved: {args.Record.SessionId}"
                : $"Session save failed: {args.Error}";
            if (args.Success)
            {
                _sessionHistory?.RefreshCommand.Execute(null);
            }
        });
    }

    private void RefreshState()
    {
        StateText = _workflow?.State.ToString() ?? "Idle";
        AlarmText = $"Active alarms: {_alarmEngine?.ActiveAlarms.Count ?? 0}";
        NodeTraces.Clear();
        if (_workflow?.LastResult is { } result)
        {
            foreach (var trace in result.Trace.Nodes)
            {
                NodeTraces.Add(trace);
            }
        }
    }

    private static void OnUi(Action action)
    {
        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher)
        {
            dispatcher.Invoke(action);
        }
        else
        {
            action();
        }
    }
}
