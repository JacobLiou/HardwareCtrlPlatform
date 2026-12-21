using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Station.Session;
using Station.Shell;
using Station.Workflow;

namespace Station.App.ViewModels;

/// <summary>One step row of the session detail panel (session store stays MVVM-free).</summary>
public sealed class SessionStepItemViewModel
{
    public SessionStepItemViewModel(SessionStepRecord step)
    {
        Name = step.Name;
        StatusText = step.Status;
        AttemptsText = step.MaxAttempts > 1 ? $"{step.Attempt}/{step.MaxAttempts}" : "";
        DurationText = step.DurationMs is { } ms ? $"{ms / 1000.0:0.0}s" : "-";
        ErrorText = step.Error ?? "";
    }

    public string Name { get; }

    public string StatusText { get; }

    public string AttemptsText { get; }

    public string DurationText { get; }

    public string ErrorText { get; }
}

/// <summary>One measurement row of the session detail panel. Values may deserialize as <see cref="JsonElement"/>.</summary>
public sealed class MeasurementItemViewModel
{
    public MeasurementItemViewModel(string key, object? value)
    {
        Key = key;
        ValueText = Format(value);
    }

    public string Key { get; }

    public string ValueText { get; }

    private static string Format(object? value) => value switch
    {
        null => "-",
        JsonElement { ValueKind: JsonValueKind.Null } => "-",
        JsonElement { ValueKind: JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False } element => element.ToString(),
        JsonElement element => element.GetRawText(),
        _ => value.ToString() ?? "-"
    };
}

/// <summary>UI projection of one <see cref="SessionSummary"/> row; detail collections fill when the row is selected.</summary>
public partial class SessionHistoryItemViewModel : ObservableObject
{
    public SessionHistoryItemViewModel(SessionSummary summary)
    {
        SessionId = summary.SessionId;
        StartedText = summary.StartedAtUtc.ToLocalTime().ToString("MM-dd HH:mm:ss");
        ResultText = summary.Result;
        ResultLight = summary.Result switch
        {
            nameof(WorkflowRunResult.Completed) => ShellStatus.Good,
            nameof(WorkflowRunResult.Faulted) => ShellStatus.Bad,
            _ => ShellStatus.Warning
        };
        DurationText = $"{summary.Duration.TotalSeconds:0.0}s";
        RecipeText = BuildRecipeText(summary);
        OperatorText = string.IsNullOrWhiteSpace(summary.OperatorId) ? "-" : summary.OperatorId!;
        StepsText = summary.StepCount.ToString();
        StateText = summary.FileState.ToString();
        FaultText = summary.FaultReason ?? "";
    }

    public Guid SessionId { get; }

    public string StartedText { get; }

    public string ResultText { get; }

    public ShellStatus ResultLight { get; }

    public string DurationText { get; }

    public string RecipeText { get; }

    public string OperatorText { get; }

    public string StepsText { get; }

    public string StateText { get; }

    public string FaultText { get; }

    public ObservableCollection<SessionStepItemViewModel> Steps { get; } = new();

    public ObservableCollection<MeasurementItemViewModel> Measurements { get; } = new();

    [ObservableProperty]
    private string _detailText = "";

    /// <summary>Project the full record into the detail panel (idempotent — clears first).</summary>
    public void PopulateDetail(SessionRecord record)
    {
        Steps.Clear();
        foreach (var step in record.Steps)
        {
            Steps.Add(new SessionStepItemViewModel(step));
        }

        Measurements.Clear();
        if (record.Measurements is not null)
        {
            foreach (var pair in record.Measurements)
            {
                Measurements.Add(new MeasurementItemViewModel(pair.Key, pair.Value));
            }
        }

        DetailText = $"{record.Steps.Count} steps"
            + (Measurements.Count > 0 ? $" · {Measurements.Count} measurements" : "");
    }

    private static string BuildRecipeText(SessionSummary summary)
    {
        if (string.IsNullOrWhiteSpace(summary.RecipeName))
        {
            return "-";
        }

        return string.IsNullOrWhiteSpace(summary.RecipeVersion)
            ? summary.RecipeName!
            : $"{summary.RecipeName} v{summary.RecipeVersion}";
    }
}

/// <summary>
/// Sessions tab (P12 field look-back): lists stored session records (pending + uploaded, newest
/// first) and shows step / measurement detail for the selected run. Refreshes automatically when a
/// run is saved or a pending session is uploaded.
/// </summary>
public partial class SessionHistoryViewModel : ObservableObject
{
    private readonly ISessionHistoryStore _store;

    public SessionHistoryViewModel(
        ISessionHistoryStore store,
        SessionRecorder? sessionRecorder = null,
        SessionUploadDispatcher? uploadDispatcher = null)
    {
        _store = store;

        if (sessionRecorder is not null)
        {
            sessionRecorder.SessionSaved += (_, _) => OnUi(() => LastLoad = LoadAsync());
        }

        if (uploadDispatcher is not null)
        {
            uploadDispatcher.SessionUploaded += (_, _) => OnUi(() => LastLoad = LoadAsync());
        }

        LastLoad = LoadAsync();
    }

    public ObservableCollection<SessionHistoryItemViewModel> Sessions { get; } = new();

    [ObservableProperty]
    private SessionHistoryItemViewModel? _selectedSession;

    [ObservableProperty]
    private string _summaryText = "No sessions yet";

    /// <summary>The load triggered by startup / refresh / save / upload events; await in tests.</summary>
    public Task? LastLoad { get; private set; }

    /// <summary>The detail load triggered by the latest selection change; await in tests.</summary>
    public Task? LastDetailLoad { get; private set; }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    partial void OnSelectedSessionChanged(SessionHistoryItemViewModel? value)
    {
        if (value is not null)
        {
            LastDetailLoad = LoadDetailAsync(value);
        }
    }

    private async Task LoadDetailAsync(SessionHistoryItemViewModel item)
    {
        var record = await _store.TryGetAsync(item.SessionId);
        if (SelectedSession == item && record is not null)
        {
            item.PopulateDetail(record);
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            var summaries = await _store.ListAsync(new SessionHistoryQuery());
            Sessions.Clear();
            foreach (var summary in summaries)
            {
                Sessions.Add(new SessionHistoryItemViewModel(summary));
            }

            SelectedSession = null;

            var pending = summaries.Count(s => s.FileState == SessionFileState.Pending);
            var passed = summaries.Count(s => s.Result == nameof(WorkflowRunResult.Completed));
            var failed = summaries.Count(s => s.Result == nameof(WorkflowRunResult.Faulted));
            SummaryText = summaries.Count == 0
                ? "No sessions yet"
                : $"{summaries.Count} session(s): {pending} pending · {passed} pass · {failed} fail";
        }
        catch (Exception ex)
        {
            SummaryText = $"Session history load failed: {ex.Message}";
        }
    }

    /// <summary>Recorder / dispatcher events arrive on background threads; WPF collections need the UI thread.</summary>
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
