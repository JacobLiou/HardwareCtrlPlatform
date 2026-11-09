using Microsoft.Extensions.Logging;

namespace Station.Workflow.Tests;

public sealed class StationWorkflowBaseLoggingTests
{
    [Fact]
    public async Task Run_lifecycle_is_logged()
    {
        var logger = new RecordingLogger();
        var workflow = new SequenceWorkflow(logger);

        await workflow.StartAsync();

        var messages = logger.Entries.Select(e => e.Message).ToList();
        Assert.Contains(messages, m => m.Contains("Workflow state → Running"));
        Assert.Contains(messages, m => m.Contains("started"));
        Assert.Contains(messages, m => m.Contains("Completed"));
        Assert.Contains(messages, m => m.Contains("steps: "));
        Assert.Contains(messages, m => m.Contains("Workflow state → Idle"));
    }

    [Fact]
    public async Task Fault_is_logged_with_reason()
    {
        var logger = new RecordingLogger();
        var workflow = new SequenceWorkflow(logger, failWith: "sensor lost");

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Fault, workflow.State);
        var messages = logger.Entries.Select(e => e.Message).ToList();
        Assert.Contains(messages, m => m.Contains("Workflow state → Fault: sensor lost"));
        Assert.Contains(messages, m => m.Contains("Faulted"));
    }

    [Fact]
    public async Task Start_rejection_is_logged_with_interlock_reasons()
    {
        var logger = new RecordingLogger();
        var workflow = new SequenceWorkflow(logger, interlocks: new[] { new FailingInterlock() });

        await Assert.ThrowsAsync<WorkflowStartRejectedException>(() => workflow.StartAsync());

        var rejection = logger.Entries.Single(e => e.Level == LogLevel.Warning);
        Assert.Contains("Start rejected", rejection.Message);
        Assert.Contains("door open", rejection.Message);
    }

    private sealed class SequenceWorkflow(
        ILogger? logger = null,
        string? failWith = null,
        IEnumerable<IWorkflowInterlock>? interlocks = null)
        : StationWorkflowBase(options: null, interlocks: interlocks, logger: logger)
    {
        protected override async Task ExecuteAsync(CancellationToken cancellationToken)
        {
            if (failWith is not null)
            {
                throw new InvalidOperationException(failWith);
            }

            await Steps.RunAsync("Step1", ct => Task.Delay(10, ct), cancellationToken: cancellationToken);
        }
    }

    private sealed class FailingInterlock : IWorkflowInterlock
    {
        public string Name => "FakeDoor";

        public bool IsSatisfied(out string? reason)
        {
            reason = "door open";
            return false;
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
