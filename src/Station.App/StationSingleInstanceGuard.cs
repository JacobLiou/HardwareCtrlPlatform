using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Station.App;

/// <summary>
/// Process-wide single-instance guard for the station app: double-launching the same station exe
/// (same assembly + install location) is rejected, while different stations copied from the
/// template do not block each other. The named mutex dies with the process, so a crashed
/// station does not block the next launch.
/// </summary>
public sealed class StationSingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private bool _disposed;

    private StationSingleInstanceGuard(Mutex mutex) => _mutex = mutex;

    /// <summary>Returns the guard, or null when another instance is already running.</summary>
    public static StationSingleInstanceGuard? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, CreateMutexName(), out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        return new StationSingleInstanceGuard(mutex);
    }

    private static string CreateMutexName()
    {
        var assemblyName = Assembly.GetEntryAssembly()?.GetName().Name ?? "Station.App";
        var locationHash = Convert.ToHexString(
            SHA1.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory)))[..12];
        return $"Global\\{assemblyName}.{locationHash}";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Ownership moved to another thread; closing the handle is enough.
        }

        _mutex.Dispose();
    }
}
