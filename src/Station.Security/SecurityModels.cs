using System.Text.Json;
using System.Text.Json.Serialization;

namespace Station.Security;

public enum OperatorRole
{
    Operator,
    Engineer,
    Maintainer,
    Admin
}

public enum SecurityOperation
{
    Read,
    ProductionWrite,
    DebugInvoke,
    AcknowledgeAlarm,
    ShelveAlarm,
    Configure,
    PublishBundle,
    ActivateBundle,
    RollbackBundle,
    InstallDriver,
    ManageSecrets
}

public sealed record OperatorIdentity(string Subject, string DisplayName, OperatorRole Role)
{
    public static OperatorIdentity LocalOperator => new("local-operator", "Local Operator", OperatorRole.Operator);
    public static OperatorIdentity Admin => new("local-admin", "Local Administrator", OperatorRole.Admin);
}

public sealed record AuthorizationDecision(
    OperatorIdentity Actor,
    SecurityOperation Operation,
    bool Allowed,
    string Reason)
{
    public void ThrowIfDenied()
    {
        if (!Allowed)
        {
            throw new OperationAuthorizationException(this);
        }
    }
}

public sealed class OperationAuthorizationException(AuthorizationDecision decision) : InvalidOperationException(decision.Reason)
{
    public AuthorizationDecision Decision { get; } = decision;
}

public sealed record SecurityAuditRecord(
    DateTimeOffset TimestampUtc,
    string Actor,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] OperatorRole Role,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] SecurityOperation Operation,
    bool Allowed,
    string Reason,
    string? Resource = null,
    string? RequestId = null);

public interface ISecurityAuditSink
{
    void Append(SecurityAuditRecord record);
}

public sealed class SecurityAuditLog : ISecurityAuditSink
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new();
    private readonly string _path;

    public SecurityAuditLog(string path) => _path = path;

    public void Append(SecurityAuditRecord record)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.AppendAllText(_path, JsonSerializer.Serialize(record, JsonOptions) + Environment.NewLine);
        }
    }
}

public interface IOperationAuthorizer
{
    OperatorIdentity CurrentOperator { get; }
    AuthorizationDecision Authorize(SecurityOperation operation, string? resource = null, string? requestId = null);
    void Require(SecurityOperation operation, string? resource = null, string? requestId = null);
}

public sealed class OperationAuthorizationPolicy : IOperationAuthorizer
{
    private readonly ISecurityAuditSink _audit;

    public OperationAuthorizationPolicy(ISecurityAuditSink audit, OperatorIdentity? currentOperator = null)
    {
        _audit = audit;
        CurrentOperator = currentOperator ?? OperatorIdentity.LocalOperator;
    }

    public OperatorIdentity CurrentOperator { get; private set; }

    public void SetOperator(OperatorIdentity identity) => CurrentOperator = identity;

    public AuthorizationDecision Authorize(SecurityOperation operation, string? resource = null, string? requestId = null)
    {
        var allowed = IsAllowed(CurrentOperator.Role, operation);
        var reason = allowed
            ? "Allowed"
            : $"Role '{CurrentOperator.Role}' is not authorized for '{operation}'.";
        var decision = new AuthorizationDecision(CurrentOperator, operation, allowed, reason);
        _audit.Append(new SecurityAuditRecord(
            DateTimeOffset.UtcNow,
            CurrentOperator.Subject,
            CurrentOperator.Role,
            operation,
            allowed,
            reason,
            resource,
            requestId));
        return decision;
    }

    public void Require(SecurityOperation operation, string? resource = null, string? requestId = null) =>
        Authorize(operation, resource, requestId).ThrowIfDenied();

    private static bool IsAllowed(OperatorRole role, SecurityOperation operation) => operation switch
    {
        SecurityOperation.Read => true,
        SecurityOperation.ProductionWrite => true,
        SecurityOperation.AcknowledgeAlarm => true,
        SecurityOperation.DebugInvoke => role >= OperatorRole.Engineer,
        SecurityOperation.ShelveAlarm => role >= OperatorRole.Engineer,
        SecurityOperation.Configure => role >= OperatorRole.Engineer,
        SecurityOperation.PublishBundle => role >= OperatorRole.Engineer,
        SecurityOperation.ActivateBundle => role >= OperatorRole.Maintainer,
        SecurityOperation.RollbackBundle => role >= OperatorRole.Maintainer,
        SecurityOperation.InstallDriver => role == OperatorRole.Admin,
        SecurityOperation.ManageSecrets => role == OperatorRole.Admin,
        _ => false
    };
}
