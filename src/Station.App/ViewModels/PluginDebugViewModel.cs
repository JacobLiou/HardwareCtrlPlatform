using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.App.Plugin;

namespace Station.App.ViewModels;

public partial class PluginDebugViewModel : ObservableObject, IDisposable
{
    private readonly PluginRuntimeHost _host;
    private readonly DispatcherTimer? _heartbeatTimer;
    private CancellationTokenSource? _executionCts;
    private CancellationTokenSource? _eventCts;

    public PluginDebugViewModel(PluginRuntimeHost host, bool startHeartbeatTimer = true)
    {
        _host = host;
        if (host.Instance is null || host.Invoker is null || host.Endpoint is null)
        {
            throw new InvalidOperationException("Plugin runtime host must be started before creating the debug view model.");
        }

        var contract = host.Instance.Package.Contract;
        DriverText = $"{contract.Manifest.DisplayName}  |  {contract.Manifest.DriverId}@{contract.Manifest.DriverVersion}  |  {host.Instance.Definition.InstanceId}";
        Actions = new ObservableCollection<PluginActionItem>(
            contract.Capabilities.Actions.Select(action => new PluginActionItem(action)));
        Properties = new ObservableCollection<PluginPropertyItem>(
            contract.Capabilities.Properties.Select(property => new PluginPropertyItem(property)));
        Events = new ObservableCollection<PluginEventItem>(
            contract.Capabilities.Events.Select(eventDescriptor => new PluginEventItem(eventDescriptor)));
        SelectedAction = Actions.FirstOrDefault();
        RefreshHostState();
        if (startHeartbeatTimer)
        {
            _heartbeatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _heartbeatTimer.Tick += (_, _) => RefreshHostState();
            _heartbeatTimer.Start();
        }
    }

    [ObservableProperty]
    private string _driverText;

    [ObservableProperty]
    private string _hostText = string.Empty;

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

    public ObservableCollection<PluginActionItem> Actions { get; }
    public ObservableCollection<PluginPropertyItem> Properties { get; }
    public ObservableCollection<PluginEventItem> Events { get; }
    public ObservableCollection<PluginArgumentItem> Arguments { get; } = new();
    public ObservableCollection<string> EventLog { get; } = new();

    [ObservableProperty]
    private PluginActionItem? _selectedAction;

    public bool HasRawArguments => SelectedAction?.Descriptor.Input.Properties is null;

    partial void OnSelectedActionChanged(PluginActionItem? value)
    {
        Arguments.Clear();
        if (value?.Descriptor.Input.Properties is not { } properties)
        {
            return;
        }

        var required = value.Descriptor.Input.Required ?? [];
        foreach (var property in properties)
        {
            var isRequired = required.Contains(property.Key, StringComparer.Ordinal);
            Arguments.Add(new PluginArgumentItem(property.Key, property.Value, isRequired)
            {
                Include = isRequired
            });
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

        IsBusy = true;
        _executionCts = new CancellationTokenSource();
        try
        {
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
                    Actor: "plugin-debug"),
                DateTimeOffset.UtcNow.AddMilliseconds(
                    action.SuggestedTimeoutMs is { } suggested
                        ? Math.Max(suggested, _host.DebugTimeoutMs)
                        : _host.DebugTimeoutMs));
            var result = await _host.Invoker!.InvokeAsync(request, _host.Endpoint!, _executionCts.Token);
            ShowResult(result);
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
            if (result.Status == InvocationStatus.Succeeded)
            {
                property.ValueText = FormatValue(result.Output);
            }

            ShowResult(result);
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
            var value = new PluginArgumentItem("value", schema, true).ToJsonValue();
            if (schema.Type != SchemaType.String && schema.EnumValues is null)
            {
                value = JsonDocument.Parse(property.ValueText).RootElement.Clone();
            }
            else if (schema.Type != SchemaType.String)
            {
                value = JsonDocument.Parse(property.ValueText).RootElement.Clone();
            }
            else
            {
                value = JsonSerializer.SerializeToElement(property.ValueText);
            }

            var result = await _host.Invoker!.WritePropertyAsync(
                new PropertyWriteRequest(
                    Guid.NewGuid().ToString("N"),
                    _host.Instance!.Definition.InstanceId,
                    property.Descriptor.Id,
                    value,
                    new InvocationContext(InvocationCallerKind.Debug)),
                _host.Endpoint!,
                CancellationToken.None);
            ShowResult(result);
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
                System.Windows.Application.Current?.Dispatcher.Invoke(() => ShowException(ex));
            }
        });
    }

    [RelayCommand]
    private void StopEvents()
    {
        _eventCts?.Cancel();
        _eventCts?.Dispose();
        _eventCts = null;
        StatusText = "Event watch stopped";
    }

    public void Dispose()
    {
        _heartbeatTimer?.Stop();
        _executionCts?.Cancel();
        StopEvents();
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

    private void AddEvent(DriverEventEnvelope envelope)
    {
        void Append()
        {
            EventLog.Insert(0, $"{envelope.OccurredAtUtc:HH:mm:ss}  {envelope.EventId}  {FormatValue(envelope.Payload)}");
            while (EventLog.Count > 100)
            {
                EventLog.RemoveAt(EventLog.Count - 1);
            }
        }

        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher)
        {
            dispatcher.Invoke(Append);
        }
        else
        {
            Append();
        }
    }

    private void ShowResult(InvocationResult result)
    {
        ResultText = $"{result.Status}  |  {result.Completion}  |  {result.Duration.TotalMilliseconds:F0} ms";
        StatusText = result.Status.ToString();
        OutputText = result.Status == InvocationStatus.Succeeded
            ? FormatValue(result.Output)
            : result.Error?.Message ?? result.DriverDiagnostic ?? string.Empty;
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

    private static string FormatValue(JsonElement? value) =>
        value is null ? string.Empty : JsonSerializer.Serialize(value.Value, PluginJson.Options);
}
