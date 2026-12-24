using System.Collections.Concurrent;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public sealed record ResourceLeaseRequest(
    string ResourceKey,
    string OwnerId,
    InvocationCallerKind Caller,
    string? RequestId = null,
    TimeSpan? WaitTimeout = null);

public sealed record ResourceLeaseSnapshot(
    string ResourceKey,
    string OwnerId,
    InvocationCallerKind Caller,
    string? RequestId,
    DateTimeOffset AcquiredAtUtc);

public sealed class ResourceBusyException : Exception
{
    public ResourceBusyException(string resourceKey, string requestedOwner, string? currentOwner)
        : base($"Resource '{resourceKey}' is busy. Requested by '{requestedOwner}', currently held by '{currentOwner ?? "unknown"}'.")
    {
        ResourceKey = resourceKey;
        RequestedOwner = requestedOwner;
        CurrentOwner = currentOwner;
    }

    public string ResourceKey { get; }
    public string RequestedOwner { get; }
    public string? CurrentOwner { get; }
}

public interface IResourceLease : IDisposable
{
    ResourceLeaseSnapshot Snapshot { get; }
}

public sealed class ResourceScheduler
{
    private readonly ConcurrentDictionary<string, ResourceGate> _gates = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IResourceLease> AcquireAsync(
        ResourceLeaseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ResourceKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.OwnerId);

        var gate = _gates.GetOrAdd(request.ResourceKey, _ => new ResourceGate());
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (request.WaitTimeout is { } timeout && timeout != Timeout.InfiniteTimeSpan)
        {
            if (timeout < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(request), "WaitTimeout must be non-negative or infinite.");
            }

            waitCts.CancelAfter(timeout);
        }

        try
        {
            await gate.Semaphore.WaitAsync(waitCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ResourceBusyException(request.ResourceKey, request.OwnerId, gate.CurrentOwner()?.OwnerId);
        }

        var snapshot = new ResourceLeaseSnapshot(
            request.ResourceKey,
            request.OwnerId,
            request.Caller,
            request.RequestId,
            DateTimeOffset.UtcNow);
        try
        {
            gate.SetOwner(snapshot);
            return new ResourceLease(gate, snapshot);
        }
        catch
        {
            gate.Semaphore.Release();
            throw;
        }
    }

    public IReadOnlyList<ResourceLeaseSnapshot> ActiveLeases() => _gates.Values
        .Select(gate => gate.CurrentOwner())
        .Where(owner => owner is not null)
        .Select(owner => owner!)
        .OrderBy(owner => owner.ResourceKey, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private sealed class ResourceGate
    {
        private readonly object _ownerLock = new();
        private ResourceLeaseSnapshot? _owner;

        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public ResourceLeaseSnapshot? CurrentOwner()
        {
            lock (_ownerLock)
            {
                return _owner;
            }
        }

        public void SetOwner(ResourceLeaseSnapshot owner)
        {
            lock (_ownerLock)
            {
                _owner = owner;
            }
        }

        public void ClearOwner(ResourceLeaseSnapshot owner)
        {
            lock (_ownerLock)
            {
                if (ReferenceEquals(_owner, owner))
                {
                    _owner = null;
                }
            }
        }
    }

    private sealed class ResourceLease : IResourceLease
    {
        private readonly ResourceGate _gate;
        private int _disposed;

        public ResourceLease(ResourceGate gate, ResourceLeaseSnapshot snapshot)
        {
            _gate = gate;
            Snapshot = snapshot;
        }

        public ResourceLeaseSnapshot Snapshot { get; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _gate.ClearOwner(Snapshot);
            _gate.Semaphore.Release();
        }
    }
}
