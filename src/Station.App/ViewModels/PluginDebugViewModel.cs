using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Device.Contracts.Tags;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.Alarms;
using Station.App.Plugin;
using Station.Security;

namespace Station.App.ViewModels;

public partial class PluginDebugViewModel : ObservableObject, IDisposable
{
    private readonly PluginRuntimeHost _host;
    private readonly IOperationAuthorizer? _authorization;
    private readonly DispatcherTimer? _heartbeatTimer;
    private readonly EventHandler<AlarmChangeEventArgs>? _alarmChangedHandler;
    private CancellationTokenSource? _executionCts;
    private CancellationTokenSource? _eventCts;
    private IReadOnlyList<PluginActionItem> _allActions = [];
    private IReadOnlyList<PluginPropertyItem> _allProperties = [];
    private IReadOnlyList<PluginEventItem> _allEvents = [];

    public PluginDebugViewModel(PluginRuntimeHost host, bool startHeartbeatTimer = true, IOperationAuthorizer? authorization = null)
    {
        _host = host;
        _authorization = authorization;
        if (host.Instance is null || host.Invoker is null || host.Endpoint is null)
        {
            throw new InvalidOperationException("Plugin runtime host must be started before creating the debug view model.");
        }

        RefreshDriverOptions();
        RefreshCapabilities();
        RefreshAlarms();
        RefreshAuditLog();
        if (host.AlarmEngine is not null)
        {
            _alarmChangedHandler = (_, _) => OnUi(RefreshAlarms);
            host.AlarmEngine.AlarmChanged += _alarmChangedHandler;
        }

        if (startHeartbeatTimer)
        {
            _heartbeatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _heartbeatTimer.Tick += (_, _) => RefreshHostState();
            _heartbeatTimer.Start();
        }
    }

    [ObservableProperty]
    private string _driverText = string.Empty;

    [ObservableProperty]
    private string _hostText = string.Empty;

    [ObservableProperty]
    private string _connectionText = string.Empty;

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private string _resultText = string.Empty;

    [ObservableProperty]
    private string _outputText = string.Empty;

    [ObservableProperty]
    private string _rawArguments = "{}";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _hasArgumentErrors;

    [ObservableProperty]
    private string _exportPath = string.Empty;

    public ObservableCollection<PluginDriverOption> DriverOptions { get; } = new();
    public ObservableCollection<PluginActionItem> Actions { get; } = new();
    public ObservableCollection<PluginPropertyItem> Properties { get; } = new();
    public ObservableCollection<PluginEventItem> Events { get; } = new();
    public ObservableCollection<PluginArgumentItem> Arguments { get; } = new();
    public ObservableCollection<string> EventLog { get; } = new();
    public ObservableCollection<string> AlarmLog { get; } = new();
    public ObservableCollection<string> AuditLog { get; } = new();
    public ObservableCollection<PluginExecutionItem> ExecutionHistory { get; } = new();

    [ObservableProperty]
    private PluginDriverOption? _selectedDriver;

    [ObservableProperty]
    private PluginActionItem? _selectedAction;

    [ObservableProperty]
    private PluginPropertyItem? _selectedProperty;

    public bool HasRawArguments => SelectedAction?.Descriptor.Input.Properties is null;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedActionChanged(PluginActionItem? value)
    {
        BuildArguments(value);
    }

    [RelayCommand]
    private async Task ApplyDriverAsync()
    {
        if (SelectedDriver is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            _authorization?.Require(SecurityOperation.Configure, SelectedDriver.DriverId);
            StopEvents();
            StatusText = "Starting selected driver...";
            await _host.SelectDriverAsync(
                SelectedDriver.DriverId,
                SelectedDriver.DriverVersion,
                cancellationToken: CancellationToken.None);
            RefreshCapabilities();
            RefreshDriverOptions();
            RefreshAlarms();
            RefreshAuditLog();
            StatusText = "Driver ready";
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        var result = await _host.Endpoint!.ConnectAsync(_host.Instance!, CancellationToken.None);
        ShowLifecycleResult("Connect", result.Success, result.Message);
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        var result = await _host.Endpoint!.DisconnectAsync(_host.Instance!, CancellationToken.None);
        ShowLifecycleResult("Disconnect", result.Success, result.Message);
    }

    [RelayCommand]
    private async Task HealthAsync()
    {
        var result = await _host.Endpoint!.GetHealthAsync(_host.Instance!, CancellationToken.None);
        ShowLifecycleResult("Health", result.IsHealthy, result.Message);
    }

    [RelayCommand]
    private async Task ExecuteAsync()
    {
        if (SelectedAction is null || IsBusy)
        {
            return;
        }

        if (!ValidateArguments())
        {
            StatusText = "Invalid arguments";
            ResultText = ArgumentErrorSummary();
            return;
        }

        IsBusy = true;
        _executionCts = new CancellationTokenSource();
        try
        {
            _authorization?.Require(SecurityOperation.DebugInvoke, SelectedAction.Descriptor.Id);
            var action = SelectedAction.Descriptor;
            var request = new InvokeRequest(
                Guid.NewGuid().ToString("N"),
                _host.Instance!.Definition.InstanceId,
                action.Id,
                BuildArguments(action),
                new InvocationContext(
                    InvocationCallerKind.Debug,
                    _host.Instance.Definition.EffectiveResourceKey,
                    NodeId: "plugin-debug",
                    Actor: _authorization?.CurrentOperator.Subject ?? "plugin-debug"),
                DateTimeOffset.UtcNow.AddMilliseconds(
                    action.SuggestedTimeoutMs is { } suggested
                        ? Math.Max(suggested, _host.DebugTimeoutMs)
                        : _host.DebugTimeoutMs));
            var result = await _host.Invoker!.InvokeAsync(request, _host.Endpoint!, _executionCts.Token);
            ShowResult(result, action.Id);
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
        finally
        {
            _executionCts.Dispose();
            _executionCts = null;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelExecute() => _executionCts?.Cancel();

    [RelayCommand]
    private async Task ReadPropertyAsync(PluginPropertyItem? property)
    {
        if (property is null)
        {
            return;
        }

        try
        {
            var result = await _host.Invoker!.ReadPropertyAsync(
                new PropertyReadRequest(
                    Guid.NewGuid().ToString("N"),
                    _host.Instance!.Definition.InstanceId,
                    property.Descriptor.Id,
                    new InvocationContext(InvocationCallerKind.Debug)),
                _host.Endpoint!,
                CancellationToken.None);
            property.Quality = QualityFor(result);
            if (result.Status == InvocationStatus.Succeeded)
            {
                property.ValueText = FormatValue(result.Output);
                if (TryGetNumber(result.Output, out var number))
                {
                    property.AddSample(number);
                }
            }

            ShowResult(result, $"read {property.Descriptor.Id}");
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
    }

    [RelayCommand]
    private async Task WritePropertyAsync(PluginPropertyItem? property)
    {
        if (property is null)
        {
            return;
        }

        try
        {
            var schema = property.Descriptor.Value;
            var value = new PluginArgumentItem("value", schema, true)
            {
                Value = property.ValueText
            }.ToJsonValue();
            var result = await _host.Invoker!.WritePropertyAsync(
                new PropertyWriteRequest(
                    Guid.NewGuid().ToString("N"),
                    _host.Instance!.Definition.InstanceId,
                    property.Descriptor.Id,
                    value,
                    new InvocationContext(InvocationCallerKind.Debug)),
                _host.Endpoint!,
                CancellationToken.None);
            property.Quality = QualityFor(result);
            ShowResult(result, $"write {property.Descriptor.Id}");
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
    }

    [RelayCommand]
    private void StartEvents()
    {
        if (_eventCts is not null || Events.Count == 0)
        {
            return;
        }

        _eventCts = new CancellationTokenSource();
        var eventCts = _eventCts;
        StatusText = "Watching events";
        _ = Task.Run(async () =>
        {
            try
            {
                var eventIds = Events.Select(item => item.Descriptor.Id).ToArray();
                await foreach (var envelope in _host.Endpoint!.SubscribeAsync(
                    _host.Instance!,
                    eventIds,
                    eventCts.Token))
                {
                    AddEvent(envelope);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                OnUi(() => ShowException(ex));
            }
        });
    }

    [RelayCommand]
    private void StopEvents()
    {
        _eventCts?.Cancel();
        _eventCts?.Dispose();
        _eventCts = null;
        if (StatusText == "Watching events")
        {
            StatusText = "Event watch stopped";
        }
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        try
        {
            ExportPath = await PluginDebugSessionExporter.ExportAsync(
                _host,
                ExecutionHistory,
                EventLog,
                Properties,
                AlarmLog);
            StatusText = "Diagnostics exported";
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
    }

    public void Dispose()
    {
        _heartbeatTimer?.Stop();
        _executionCts?.Cancel();
        StopEvents();
        if (_host.AlarmEngine is not null && _alarmChangedHandler is not null)
        {
            _host.AlarmEngine.AlarmChanged -= _alarmChangedHandler;
        }
    }

    private void RefreshDriverOptions()
    {
        var currentDriverId = _host.Instance?.Definition.DriverId;
        var currentVersion = _host.Instance?.Definition.DriverVersion;
        DriverOptions.Clear();
        foreach (var package in _host.DiscoverDrivers())
        {
            DriverOptions.Add(new PluginDriverOption(package.DriverId, package.DriverVersion, package.Contract.Manifest.DisplayName));
        }

        SelectedDriver = DriverOptions.FirstOrDefault(option =>
            option.DriverId == currentDriverId && option.DriverVersion == currentVersion) ?? DriverOptions.FirstOrDefault();
    }

    private void RefreshCapabilities()
    {
        var contract = _host.Instance!.Package.Contract;
        DriverText = $"{contract.Manifest.DisplayName}  |  {contract.Manifest.DriverId}@{contract.Manifest.DriverVersion}  |  {_host.Instance.Definition.InstanceId}";
        ConnectionText = contract.Capabilities.Connection.Parameters.Count == 0
            ? "No connection parameters required."
            : $"Connection parameters: {string.Join(", ", contract.Capabilities.Connection.Parameters.Select(parameter => parameter.Name))}";
        _allActions = contract.Capabilities.Actions.Select(action => new PluginActionItem(action)).ToArray();
        _allProperties = contract.Capabilities.Properties.Select(property => new PluginPropertyItem(property)).ToArray();
        _allEvents = contract.Capabilities.Events.Select(eventDescriptor => new PluginEventItem(eventDescriptor)).ToArray();
        EventLog.Clear();
        ExecutionHistory.Clear();
        ApplyFilter();
        RefreshHostState();
    }

    private void ApplyFilter()
    {
        var query = SearchText?.Trim() ?? string.Empty;
        static bool Matches(string query, params string?[] values) =>
            query.Length == 0 || values.Any(value => value?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);

        ReplaceCollection(Actions, _allActions.Where(action => Matches(
            query,
            action.Descriptor.Id,
            action.Descriptor.DisplayName,
            action.Descriptor.Description)));
        ReplaceCollection(Properties, _allProperties.Where(property => Matches(
            query,
            property.Descriptor.Id,
            property.Descriptor.DisplayName,
            property.Descriptor.Description)));
        ReplaceCollection(Events, _allEvents.Where(eventItem => Matches(
            query,
            eventItem.Descriptor.Id,
            eventItem.Descriptor.DisplayName,
            eventItem.Descriptor.Description)));

        if (SelectedAction is null || !Actions.Contains(SelectedAction))
        {
            SelectedAction = Actions.FirstOrDefault();
        }

        if (SelectedProperty is null || !Properties.Contains(SelectedProperty))
        {
            SelectedProperty = Properties.FirstOrDefault();
        }
    }

    private void BuildArguments(PluginActionItem? action)
    {
        foreach (var argument in Arguments)
        {
            argument.Changed -= OnArgumentsChanged;
        }

        Arguments.Clear();
        HasArgumentErrors = false;
        if (action?.Descriptor.Input.Properties is not { } properties)
        {
            return;
        }

        var required = action.Descriptor.Input.Required ?? [];
        foreach (var property in properties)
        {
            var isRequired = required.Contains(property.Key, StringComparer.Ordinal);
            var argument = new PluginArgumentItem(property.Key, property.Value, isRequired)
            {
                Include = isRequired
            };
            argument.Changed += OnArgumentsChanged;
            Arguments.Add(argument);
        }

        ValidateArguments();
    }

    private void OnArgumentsChanged() => ValidateArguments();

    private bool ValidateArguments()
    {
        if (SelectedAction is null)
        {
            HasArgumentErrors = false;
            return true;
        }

        var hasErrors = false;
        foreach (var argument in Arguments)
        {
            try
            {
                var errors = ValueSchemaValidator.ValidateValue(
                    argument.ToJsonValue(),
                    argument.Schema,
                    $"arguments.{argument.Name}");
                argument.ErrorText = string.Join("; ", errors);
            }
            catch (Exception ex)
            {
                argument.ErrorText = ex.Message;
            }

            hasErrors |= argument.HasError;
        }

        if (!hasErrors && SelectedAction.Descriptor.Input.Properties is null)
        {
            try
            {
                _ = BuildArguments(SelectedAction.Descriptor);
            }
            catch (Exception ex)
            {
                ResultText = ex.Message;
                hasErrors = true;
            }
        }

        HasArgumentErrors = hasErrors;
        return !hasErrors;
    }

    private JsonElement BuildArguments(ActionDescriptor action)
    {
        if (action.Input.Properties is null)
        {
            return JsonDocument.Parse(RawArguments).RootElement.Clone();
        }

        var values = new Dictionary<string, object?>();
        foreach (var argument in Arguments)
        {
            if (argument.Include || argument.Required)
            {
                values[argument.Name] = argument.ToJsonValue();
            }
        }

        return JsonSerializer.SerializeToElement(values, PluginJson.Options);
    }

    private string ArgumentErrorSummary()
    {
        var errors = Arguments
            .Where(argument => argument.HasError)
            .Select(argument => $"{argument.Name}: {argument.ErrorText}")
            .ToArray();
        return errors.Length > 0 ? string.Join(Environment.NewLine, errors) : ResultText;
    }

    private void AddEvent(DriverEventEnvelope envelope)
    {
        OnUi(() =>
        {
            EventLog.Insert(0, $"{envelope.OccurredAtUtc:HH:mm:ss}  {envelope.EventId}  {FormatValue(envelope.Payload)}");
            while (EventLog.Count > 100)
            {
                EventLog.RemoveAt(EventLog.Count - 1);
            }
        });
    }

    private void ShowResult(InvocationResult result, string operation)
    {
        ResultText = $"{result.Status}  |  {result.Completion}  |  {result.Duration.TotalMilliseconds:F0} ms";
        StatusText = result.Status.ToString();
        OutputText = result.Status == InvocationStatus.Succeeded
            ? FormatValue(result.Output)
            : result.Error?.Message ?? result.DriverDiagnostic ?? string.Empty;
        ExecutionHistory.Insert(0, new PluginExecutionItem(
            operation,
            result.Status.ToString(),
            result.Completion.ToString(),
            result.Duration.TotalMilliseconds,
            OutputText,
            result.Error?.Message,
            DateTimeOffset.UtcNow));
        while (ExecutionHistory.Count > 100)
        {
            ExecutionHistory.RemoveAt(ExecutionHistory.Count - 1);
        }

        RefreshAuditLog();
        RefreshHostState();
    }

    private void ShowLifecycleResult(string operation, bool success, string? message)
    {
        StatusText = success ? $"{operation} succeeded" : $"{operation} failed";
        ResultText = message ?? string.Empty;
        RefreshHostState();
    }

    private void ShowException(Exception ex)
    {
        StatusText = "Error";
        ResultText = ex.Message;
    }

    private void RefreshHostState()
    {
        HostText = $"Host PID: {_host.ProcessId?.ToString() ?? "-"}  |  Heartbeat: {_host.LastHeartbeatUtc?.ToLocalTime().ToString("HH:mm:ss") ?? "-"}  {_host.LastHeartbeatError}";
    }

    private void RefreshAlarms()
    {
        AlarmLog.Clear();
        if (_host.AlarmEngine is null)
        {
            return;
        }

        foreach (var alarm in _host.AlarmEngine.ActiveAlarms)
        {
            AlarmLog.Add($"{alarm.TriggeredAtUtc:HH:mm:ss}  {alarm.Definition.AlarmId}  |  {alarm.Definition.Severity}  |  {alarm.Definition.Message}");
        }
    }

    private void RefreshAuditLog()
    {
        AuditLog.Clear();
        foreach (var entry in _host.Auditor.GetRecent())
        {
            AuditLog.Add($"{entry.TimestampUtc:HH:mm:ss}  {entry.ActionId}  |  {entry.Status}  |  {entry.ErrorCode ?? "-"}  |  {entry.DurationMs:F0} ms  |  {entry.RequestId}");
        }
    }

    private static TagQuality QualityFor(InvocationResult result) => result.Status switch
    {
        InvocationStatus.Succeeded => TagQuality.Good,
        InvocationStatus.TimedOut => TagQuality.Stale,
        InvocationStatus.Indeterminate => TagQuality.Unknown,
        _ => TagQuality.Bad
    };

    private static bool TryGetNumber(JsonElement? output, out double number)
    {
        number = 0;
        if (output is null)
        {
            return false;
        }

        if (output.Value.ValueKind == JsonValueKind.Number)
        {
            number = output.Value.GetDouble();
            return true;
        }

        if (output.Value.ValueKind == JsonValueKind.Object &&
            output.Value.TryGetProperty("value", out var value) &&
            value.ValueKind == JsonValueKind.Number)
        {
            number = value.GetDouble();
            return true;
        }

        return false;
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }

    private static string FormatValue(JsonElement? value) =>
        value is null ? string.Empty : JsonSerializer.Serialize(value.Value, PluginJson.Options);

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
