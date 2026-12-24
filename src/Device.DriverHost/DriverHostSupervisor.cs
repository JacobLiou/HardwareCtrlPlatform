using System.Diagnostics;
using System.Text;
using Device.Plugin.Contracts;

namespace Device.DriverHost;

public sealed record DriverHostStartInfo(
    string FilePath,
    string Arguments,
    string PipeName,
    string DriverId,
    string DriverVersion,
    string? WorkingDirectory = null,
    string ContractVersion = PluginContractVersion.Current,
    TimeSpan? StartupTimeout = null,
    TimeSpan? ConnectionTimeout = null,
    TimeSpan? HeartbeatInterval = null,
    IReadOnlyDictionary<string, string>? Environment = null);

public sealed class DriverHostSupervisor : IAsyncDisposable
{
    private readonly DriverHostStartInfo _startInfo;
    private readonly StringBuilder _standardOutput = new();
    private readonly StringBuilder _standardError = new();
    private readonly object _outputLock = new();
    private Process? _process;
    private RemoteDriverEndpoint? _endpoint;
    private bool _stopped;

    public DriverHostSupervisor(DriverHostStartInfo startInfo)
    {
        _startInfo = startInfo ?? throw new ArgumentNullException(nameof(startInfo));
    }

    public int? ProcessId => _process?.Id;
    public bool HasExited => _process?.HasExited ?? true;
    public string StandardOutput => ReadOutput(_standardOutput);
    public string StandardError => ReadOutput(_standardError);

    public async Task<RemoteDriverEndpoint> StartAsync(CancellationToken cancellationToken = default)
    {
        if (_process is not null)
        {
            throw new InvalidOperationException("The driver host process has already been started.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = _startInfo.FilePath,
            Arguments = _startInfo.Arguments,
            WorkingDirectory = _startInfo.WorkingDirectory ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var pair in _startInfo.Environment ?? new Dictionary<string, string>())
        {
            startInfo.Environment[pair.Key] = pair.Value;
        }

        _process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start Driver Host process.");
        _process.OutputDataReceived += (_, args) => Append(_standardOutput, args.Data);
        _process.ErrorDataReceived += (_, args) => Append(_standardError, args.Data);
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        var startupTimeout = _startInfo.StartupTimeout ?? TimeSpan.FromSeconds(5);
        using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        startupCts.CancelAfter(startupTimeout);
        Exception? lastError = null;

        try
        {
            while (true)
            {
                startupCts.Token.ThrowIfCancellationRequested();
                if (_process.HasExited)
                {
                    throw new InvalidOperationException(
                        $"Driver Host exited before becoming ready (code {_process.ExitCode}): {StandardError}");
                }

                var endpoint = new RemoteDriverEndpoint(
                    _startInfo.PipeName,
                    _startInfo.DriverId,
                    _startInfo.DriverVersion,
                    _startInfo.ContractVersion,
                    _startInfo.ConnectionTimeout ?? TimeSpan.FromMilliseconds(150),
                    _startInfo.HeartbeatInterval ?? TimeSpan.FromSeconds(1));
                try
                {
                    await endpoint.OpenAsync(startupCts.Token);
                    _endpoint = endpoint;
                    return endpoint;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    await endpoint.DisposeAsync();
                    await Task.Delay(50, startupCts.Token);
                }
            }
        }
        catch
        {
            await StopAsync(CancellationToken.None);
            throw new InvalidOperationException(
                $"Driver Host did not become ready within {startupTimeout}: {lastError?.Message}. {StandardError}",
                lastError);
        }
    }

    public void Kill()
    {
        if (_process is { HasExited: false })
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        if (_endpoint is not null)
        {
            try
            {
                await _endpoint.ShutdownAsync(cancellationToken);
            }
            catch
            {
            }

            await _endpoint.DisposeAsync();
            _endpoint = null;
        }

        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited && !_process.WaitForExit(500))
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit();
                }
            }
            finally
            {
                _process.Dispose();
                _process = null;
            }
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private void Append(StringBuilder target, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_outputLock)
        {
            target.AppendLine(line);
        }
    }

    private string ReadOutput(StringBuilder source)
    {
        lock (_outputLock)
        {
            return source.ToString();
        }
    }
}
