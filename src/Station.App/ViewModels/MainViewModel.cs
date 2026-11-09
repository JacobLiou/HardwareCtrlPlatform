using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Device.Hosting;
using Microsoft.Extensions.Configuration;
using Station.Alarms;
using Station.Session;
using Station.Shell;
using Station.Workflow;
using ShellAlarmSeverity = Station.Shell.AlarmSeverity;
using DomainAlarmSeverity = Station.Alarms.AlarmSeverity;

namespace Station.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private const int MaxLogLines = 200;
    private const int MaxHistoryRows = 100;
    private static readonly TimeSpan DefaultShelveDuration = TimeSpan.FromMinutes(30);

    private readonly IStationWorkflow _workflow;
    private readonly SessionRecorder? _sessionRecorder;
    private readonly IAlarmEngine? _alarmEngine;
    private readonly IAlarmHistoryStore? _alarmHistory;
    private readonly SessionUploadDispatcher? _uploadDispatcher;
    private readonly Dictionary<WorkflowStepTrace, StepTraceItemViewModel> _stepItems = new();
    private readonly DispatcherTimer? _elapsedTimer;
    private DateTimeOffset _runStartedAt = DateTimeOffset.MinValue;

    public MainViewModel(
        IStationWorkflow workflow,
        IConfiguration configuration,
        IDeviceRegistrationSummary devices,
        SessionRecorder? sessionRecorder = null,
        IAlarmEngine? alarmEngine = null,
        SessionUploadDispatcher? uploadDispatcher = null,
        IAlarmHistoryStore? alarmHistory = null)
    {
        _workflow = workflow;
        _sessionRecorder = sessionRecorder;
        _alarmEngine = alarmEngine;
        _alarmHistory = alarmHistory;
        _uploadDispatcher = uploadDispatcher;

        var version = GetType().Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        Title = $"{configuration["Station:DisplayName"] ?? "Station Template"} v{version}";
        DevicesText = $"Devices registered: {devices.Count}";

        _workflow.StateChanged += (_, state) => OnUi(() => RefreshState(state));
        _workflow.StepTraceChanged += (_, trace) => OnUi(() => HandleStepTrace(trace));
        _workflow.RunCompleted += (_, trace) => OnUi(() => HandleRunCompleted(trace));
        if (_sessionRecorder is not null)
        {
            _sessionRecorder.SessionSaved += (_, e) => OnUi(() => HandleSessionSaved(e));
        }

        if (_alarmEngine is not null)
        {
            _alarmEngine.AlarmChanged += (_, e) => OnUi(() => HandleAlarmChanged(e));
            RefreshAlarms();
        }

        if (_alarmHistory is not null)
        {
            RefreshHistory();
        }

        if (_uploadDispatcher is not null)
        {
            _uploadDispatcher.SessionUploaded += (_, e) => OnUi(() => HandleSessionUploaded(e));
            UploadText = "Upload: idle";
        }

        _elapsedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _elapsedTimer.Tick += (_, _) => RefreshElapsed();

        RefreshState(_workflow.State);
    }

    [ObservableProperty]
    private string _title = "Station Template";

    [ObservableProperty]
    private string _stateText = WorkstationState.Idle.ToString();

    [ObservableProperty]
    private ShellStatus _stateLightStatus = ShellStatus.Neutral;

    [ObservableProperty]
    private string _faultText = "";

    [ObservableProperty]
    private string _interlockText = "";

    [ObservableProperty]
    private string _devicesText = "Devices registered: 0";

    [ObservableProperty]
    private string _runElapsedText = "";

    [ObservableProperty]
    private string _lastSessionText = "No session saved yet";

    [ObservableProperty]
    private string _uploadText = "";

    [ObservableProperty]
    private string _alarmBannerText = "";

    [ObservableProperty]
    private ShellAlarmSeverity _alarmBannerSeverity = ShellAlarmSeverity.Warning;

    [ObservableProperty]
    private bool _hasActiveAlarms;

    [ObservableProperty]
    private string _shelvedText = "";

    [ObservableProperty]
    private string _alarmStatsText = "";

    public ObservableCollection<AlarmItemViewModel> Alarms { get; } = new();

    public ObservableCollection<AlarmHistoryItemViewModel> AlarmHistory { get; } = new();

    public ObservableCollection<StepTraceItemViewModel> Steps { get; } = new();

    public ObservableCollection<string> RunLog { get; } = new();

    [ObservableProperty]
    private bool _canStart;

    [ObservableProperty]
    private bool _canAbort;

    [ObservableProperty]
    private bool _canReset;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        try
        {
            await _workflow.StartAsync();
        }
        catch (WorkflowStartRejectedException ex)
        {
            InterlockText = string.Join("; ", ex.Reasons);
            Log($"Start rejected: {InterlockText}");
            return;
        }
        finally
        {
            RefreshState(_workflow.State);
        }
    }

    [RelayCommand(CanExecute = nameof(CanAbort))]
    private async Task AbortAsync()
    {
        await _workflow.AbortAsync();
        RefreshState(_workflow.State);
    }

    [RelayCommand(CanExecute = nameof(CanReset))]
    private async Task ResetAsync()
    {
        await _workflow.ResetAsync();
        RefreshState(_workflow.State);
    }

    [RelayCommand]
    private void AcknowledgeAlarm(string? alarmId)
    {
        if (string.IsNullOrWhiteSpace(alarmId) || _alarmEngine is null)
        {
            return;
        }

        _alarmEngine.TryAcknowledge(alarmId);
    }

    [RelayCommand]
    private void AcknowledgeAllAlarms()
    {
        _alarmEngine?.AcknowledgeAll();
    }

    [RelayCommand]
    private void ShelveAlarm(string? alarmId)
    {
        if (string.IsNullOrWhiteSpace(alarmId) || _alarmEngine is null)
        {
            return;
        }

        if (_alarmEngine.TryShelve(alarmId, DefaultShelveDuration, reason: $"UI shelve {DefaultShelveDuration.TotalMinutes:0}m"))
        {
            Log($"Alarm shelved: {alarmId} for {DefaultShelveDuration.TotalMinutes:0} min");
            RefreshAlarms();
            RefreshHistory();
        }
    }

    [RelayCommand]
    private void UnshelveAlarm(string? alarmId)
    {
        if (string.IsNullOrWhiteSpace(alarmId) || _alarmEngine is null)
        {
            return;
        }

        if (_alarmEngine.TryUnshelve(alarmId))
        {
            Log($"Alarm unshelved: {alarmId}");
            RefreshAlarms();
            RefreshHistory();
        }
    }

    [RelayCommand]
    private async Task UploadNowAsync()
    {
        if (_uploadDispatcher is null)
        {
            return;
        }

        UploadText = "Upload: running…";
        try
        {
            var sent = await _uploadDispatcher.UploadPendingAsync();
            UploadText = $"Upload: {sent} session(s) sent, {_uploadDispatcher.PendingCount} pending";
        }
        catch (Exception ex)
        {
            UploadText = $"Upload failed: {ex.Message}";
        }
    }

    private void RefreshState(WorkstationState state)
    {
        StateText = state.ToString();
        StateLightStatus = state switch
        {
            WorkstationState.Running => ShellStatus.Running,
            WorkstationState.Fault => ShellStatus.Bad,
            _ => ShellStatus.Neutral
        };
        FaultText = _workflow.FaultInfo is null
            ? ""
            : $"Fault: {_workflow.FaultInfo.Reason}";
        CanStart = state == WorkstationState.Idle;
        CanAbort = state == WorkstationState.Running;
        CanReset = state == WorkstationState.Fault;

        StartCommand.NotifyCanExecuteChanged();
        AbortCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();

        if (state == WorkstationState.Running)
        {
            InterlockText = "";
            _runStartedAt = DateTimeOffset.UtcNow;
            _stepItems.Clear();
            Steps.Clear();
            RunLog.Clear();
            Log($"Run {_workflow.RunId:N} started");
            _elapsedTimer?.Start();
        }
        else
        {
            _elapsedTimer?.Stop();
        }
    }

    private void HandleStepTrace(WorkflowStepTrace trace)
    {
        if (!_stepItems.TryGetValue(trace, out var item))
        {
            item = new StepTraceItemViewModel(trace);
            _stepItems[trace] = item;
            Steps.Add(item);
        }

        item.UpdateFromTrace();

        var attempt = trace.MaxAttempts > 1 ? $" (attempt {trace.Attempt}/{trace.MaxAttempts})" : "";
        Log($"Step {trace.Name}: {trace.Status}{attempt}");
    }

    private void HandleRunCompleted(WorkflowRunTrace trace)
    {
        Log($"Run {trace.RunId:N} {trace.Result} in {trace.Duration.TotalSeconds:0.0}s" +
            (trace.Fault is null ? "" : $" — {trace.Fault.Reason}"));
        RunElapsedText = $"{trace.Duration.TotalSeconds:0.0}s";
        RefreshElapsed();
    }

    private void HandleSessionSaved(SessionSavedEventArgs e)
    {
        LastSessionText = e.Success
            ? $"Session {e.Record.SessionId:N} saved to pending ({e.Record.Result}, {e.Record.Steps.Count} steps)"
            : $"Session save FAILED: {e.Error}";
        Log(LastSessionText);
    }

    private void HandleSessionUploaded(SessionUploadedEventArgs e)
    {
        Log(e.Success
            ? $"Session {e.SessionId:N} uploaded via {e.Message} ({e.Attempts} attempt(s))"
            : $"Session upload FAILED (stays pending): {e.Message}");
        UploadText = $"Upload: {_uploadDispatcher?.PendingCount ?? 0} pending";
    }

    private void HandleAlarmChanged(AlarmChangeEventArgs e)
    {
        Log(e.Kind switch
        {
            AlarmChangeKind.Triggered => $"Alarm triggered: {e.Alarm.AlarmId} ({e.Alarm.TriggerText})",
            AlarmChangeKind.Acknowledged => $"Alarm acknowledged: {e.Alarm.AlarmId}",
            AlarmChangeKind.Shelved => $"Alarm shelved: {e.Alarm.AlarmId} ({e.Detail ?? "no reason"})",
            AlarmChangeKind.Unshelved => $"Alarm unshelved: {e.Alarm.AlarmId} ({e.Detail ?? ""})",
            _ => $"Alarm cleared: {e.Alarm.AlarmId}"
        });
        RefreshAlarms();
        RefreshHistory();
    }

    private void RefreshAlarms()
    {
        if (_alarmEngine is null)
        {
            return;
        }

        var active = _alarmEngine.ActiveAlarms;
        Alarms.Clear();
        foreach (var alarm in active)
        {
            var message = string.IsNullOrEmpty(alarm.Definition.Message)
                ? alarm.Definition.SourceTagId
                : alarm.Definition.Message;
            Alarms.Add(new AlarmItemViewModel
            {
                AlarmId = alarm.AlarmId,
                DisplayText = $"{alarm.AlarmId} — {message} ({alarm.TriggerText})",
                SeverityText = alarm.Definition.Severity.ToString(),
                TriggeredText = alarm.TriggeredAtUtc.ToLocalTime().ToString("HH:mm:ss"),
                AckText = alarm.IsAcknowledged ? "ACK" : "",
                SeverityLight = alarm.Definition.Severity == DomainAlarmSeverity.Error ? ShellStatus.Bad : ShellStatus.Warning,
                CanAck = !alarm.IsAcknowledged
            });
        }

        HasActiveAlarms = active.Count > 0;
        AlarmBannerSeverity = active.Any(a => a.Definition.Severity == DomainAlarmSeverity.Error)
            ? ShellAlarmSeverity.Error
            : ShellAlarmSeverity.Warning;
        AlarmBannerText = HasActiveAlarms
            ? $"{active.Count} active alarm(s): {string.Join(", ", active.Select(a => a.AlarmId))}"
            : "";

        var shelved = _alarmEngine.ShelvedAlarms;
        ShelvedText = shelved.Count == 0
            ? ""
            : $"Shelved: {string.Join(", ", shelved.Select(s =>
                $"{s.AlarmId} until {s.ExpiresAtUtc.ToLocalTime().ToString("HH:mm:ss")}"))}";
    }

    private void RefreshHistory()
    {
        if (_alarmHistory is null)
        {
            return;
        }

        var events = _alarmHistory.Query(new AlarmHistoryQuery { MaxCount = MaxHistoryRows });
        AlarmHistory.Clear();
        foreach (var alarmEvent in events)
        {
            AlarmHistory.Add(new AlarmHistoryItemViewModel(alarmEvent));
        }

        var statistics = _alarmHistory.GetStatistics(3);
        AlarmStatsText = statistics.Count == 0
            ? ""
            : "Alarm stats (triggers): " + string.Join(", ", statistics.Select(s => $"{s.AlarmId}×{s.Count}"));
    }

    private void RefreshElapsed()
    {
        if (_workflow.State == WorkstationState.Running)
        {
            RunElapsedText = $"{(DateTimeOffset.UtcNow - _runStartedAt).TotalSeconds:0.0}s";
        }

        foreach (var item in Steps)
        {
            if (item.IsRunning)
            {
                item.RefreshElapsed();
            }
        }
    }

    private void Log(string line)
    {
        RunLog.Add($"{DateTime.Now:HH:mm:ss.fff}  {line}");
        while (RunLog.Count > MaxLogLines)
        {
            RunLog.RemoveAt(0);
        }
    }

    /// <summary>Workflow events arrive on the run thread; WPF collections need the UI thread.</summary>
    private static void OnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }
}
