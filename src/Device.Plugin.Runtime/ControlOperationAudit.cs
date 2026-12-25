using System.Collections.Concurrent;
using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public sealed record ControlOperationAuditEntry(
    DateTimeOffset TimestampUtc,
    string RequestId,
    string DeviceInstanceId,
    string? DeviceAlias,
    string ResourceKey,
    string ActionId,
    string DriverId,
    string DriverVersion,
    InvocationCallerKind Caller,
    Guid? RunId,
    string? NodeId,
    string? Actor,
    InvocationStatus Status,
    CompletionCertainty Completion,
    string? ErrorCode,
    string? Message,
    double DurationMs);

public interface IControlOperationAuditor
{
    void Record(ControlOperationAuditEntry entry);
    IReadOnlyList<ControlOperationAuditEntry> GetRecent(int maxCount = 200);
}

public sealed class InMemoryControlOperationAuditor : IControlOperationAuditor
{
    private readonly ConcurrentQueue<ControlOperationAuditEntry> _entries = new();
    private readonly int _capacity;

    public InMemoryControlOperationAuditor(int capacity = 200)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
    }

    public void Record(ControlOperationAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entries.Enqueue(entry);
        while (_entries.Count > _capacity && _entries.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<ControlOperationAuditEntry> GetRecent(int maxCount = 200)
    {
        if (maxCount <= 0)
        {
            return [];
        }

        var entries = _entries.ToList();
        entries.Reverse();
        return entries.Take(maxCount).ToArray();
    }
}

public static class ControlOperationAuditEntryFactory
{
    public static ControlOperationAuditEntry Create(
        InvokeRequest request,
        DeviceInstance instance,
        InvocationResult result,
        IEnumerable<string>? additionalSecrets = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(result);

        var secrets = GetSecrets(instance)
            .Concat(additionalSecrets ?? [])
            .Concat(request.Context.SecretValues?.Values ?? Enumerable.Empty<string>())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        return new ControlOperationAuditEntry(
            result.CompletedAtUtc,
            request.RequestId,
            request.DeviceInstanceId,
            request.Context.DeviceAlias,
            request.Context.ResourceKey ?? instance.Definition.EffectiveResourceKey,
            request.ActionId,
            instance.Definition.DriverId,
            instance.Definition.DriverVersion,
            request.Context.Caller,
            request.Context.RunId,
            request.Context.NodeId,
            request.Context.Actor,
            result.Status,
            result.Completion,
            result.Error?.Code.ToString(),
            Redact(result.Error?.Message, secrets),
            result.Duration.TotalMilliseconds);
    }

    private static IReadOnlyList<string> GetSecrets(DeviceInstance instance)
    {
        var secretNames = instance.Package.Contract.Capabilities.Connection.Parameters
            .Where(parameter => parameter.Secret)
            .Select(parameter => parameter.Name)
            .ToArray();
        var secrets = new List<string>();

        foreach (var pair in instance.Definition.ConnectionValues ?? new Dictionary<string, JsonElement?>())
        {
            if (secretNames.Any(name => string.Equals(name, pair.Key, StringComparison.OrdinalIgnoreCase)) &&
                pair.Value is { ValueKind: JsonValueKind.String } value)
            {
                secrets.Add(value.GetString() ?? string.Empty);
            }
        }

        foreach (var pair in instance.Definition.SecretReferences ?? new Dictionary<string, string>())
        {
            secrets.Add(pair.Value);
        }

        return secrets.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
    }

    private static string? Redact(string? text, IEnumerable<string> secrets)
    {
        if (text is null)
        {
            return null;
        }

        return secrets.Aggregate(text, (current, secret) =>
            current.Replace(secret, "***", StringComparison.Ordinal));
    }
}
