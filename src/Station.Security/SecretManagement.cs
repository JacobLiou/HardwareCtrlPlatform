using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Station.Flow.Contracts;

namespace Station.Security;

public enum DpapiScope
{
    CurrentUser,
    LocalMachine
}

public sealed class SecretAccessPolicy
{
    private readonly IReadOnlyDictionary<string, IReadOnlyCollection<string>> _allowedInstances;

    public SecretAccessPolicy(IReadOnlyDictionary<string, IReadOnlyCollection<string>>? allowedInstances = null)
    {
        _allowedInstances = new Dictionary<string, IReadOnlyCollection<string>>(
            allowedInstances ?? new Dictionary<string, IReadOnlyCollection<string>>(),
            StringComparer.OrdinalIgnoreCase);
    }

    public bool Allows(string secretName, string instanceId) =>
        !_allowedInstances.TryGetValue(secretName, out var instances) || instances.Contains(instanceId, StringComparer.OrdinalIgnoreCase);
}

public sealed record SecretAccessAuditRecord(
    DateTimeOffset TimestampUtc,
    string Actor,
    string SecretName,
    string Provider,
    string InstanceId,
    bool Allowed,
    string Reason);

public interface ISecretAccessAuditSink
{
    void Append(SecretAccessAuditRecord record);
}

public sealed class SecretAccessAuditLog(string path) : ISecretAccessAuditSink
{
    private readonly object _gate = new();

    public void Append(SecretAccessAuditRecord record)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.AppendAllText(path, JsonSerializer.Serialize(record) + Environment.NewLine);
        }
    }
}

public sealed class SecretAccessDeniedException(string secretName, string instanceId, string reason, Exception? inner = null)
    : InvalidOperationException(reason, inner)
{
    public string SecretName { get; } = secretName;
    public string InstanceId { get; } = instanceId;
}

public interface ISecretStore
{
    Task SetAsync(SecretReference reference, string value, CancellationToken cancellationToken = default);
    Task<string?> ResolveAsync(SecretReference reference, CancellationToken cancellationToken = default);
    Task DeleteAsync(SecretReference reference, CancellationToken cancellationToken = default);
}

public interface ISecretResolver
{
    Task<string> ResolveAsync(
        SecretReference reference,
        string instanceId,
        OperatorIdentity actor,
        CancellationToken cancellationToken = default);
}

public sealed class SecretRefResolver(
    ISecretStore store,
    SecretAccessPolicy? accessPolicy = null,
    ISecretAccessAuditSink? audit = null) : ISecretResolver
{
    private readonly SecretAccessPolicy _accessPolicy = accessPolicy ?? new SecretAccessPolicy();

    public async Task<string> ResolveAsync(
        SecretReference reference,
        string instanceId,
        OperatorIdentity actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!_accessPolicy.Allows(reference.Name, instanceId))
        {
            var reason = $"Secret '{reference.Name}' is not allowed for instance '{instanceId}'.";
            audit?.Append(new SecretAccessAuditRecord(
                DateTimeOffset.UtcNow,
                actor.Subject,
                reference.Name,
                reference.Provider,
                instanceId,
                false,
                reason));
            throw new SecretAccessDeniedException(reference.Name, instanceId, reason);
        }

        try
        {
            var value = string.Equals(reference.Provider, "Environment", StringComparison.OrdinalIgnoreCase)
                ? Environment.GetEnvironmentVariable(reference.Reference)
                : await store.ResolveAsync(reference, cancellationToken);
            if (string.IsNullOrEmpty(value))
            {
                throw new SecretAccessDeniedException(reference.Name, instanceId, $"Secret '{reference.Name}' was not found.");
            }

            audit?.Append(new SecretAccessAuditRecord(
                DateTimeOffset.UtcNow,
                actor.Subject,
                reference.Name,
                reference.Provider,
                instanceId,
                true,
                "Resolved"));
            return value;
        }
        catch (SecretAccessDeniedException ex)
        {
            audit?.Append(new SecretAccessAuditRecord(
                DateTimeOffset.UtcNow,
                actor.Subject,
                reference.Name,
                reference.Provider,
                instanceId,
                false,
                ex.Message));
            throw;
        }
        catch (Exception ex)
        {
            var reason = $"Secret '{reference.Name}' could not be resolved.";
            audit?.Append(new SecretAccessAuditRecord(
                DateTimeOffset.UtcNow,
                actor.Subject,
                reference.Name,
                reference.Provider,
                instanceId,
                false,
                reason));
            throw new SecretAccessDeniedException(reference.Name, instanceId, reason, ex);
        }
    }
}

public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _root;
    private readonly DpapiScope _scope;

    public DpapiSecretStore(string rootDirectory, DpapiScope scope = DpapiScope.CurrentUser)
    {
        _root = Path.GetFullPath(rootDirectory);
        _scope = scope;
    }

    public async Task SetAsync(SecretReference reference, string value, CancellationToken cancellationToken = default)
    {
        ValidateReference(reference);
        ArgumentNullException.ThrowIfNull(value);
        var plain = Encoding.UTF8.GetBytes(value);
        byte[] protectedBytes;
        try
        {
            protectedBytes = DpapiNative.Protect(plain, _scope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        var path = SecretPath(reference);
        Directory.CreateDirectory(_root);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, protectedBytes, cancellationToken);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedBytes);
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public async Task<string?> ResolveAsync(SecretReference reference, CancellationToken cancellationToken = default)
    {
        ValidateReference(reference);
        var path = SecretPath(reference);
        if (!File.Exists(path))
        {
            return null;
        }

        var protectedBytes = await File.ReadAllBytesAsync(path, cancellationToken);
        byte[]? plain = null;
        try
        {
            plain = DpapiNative.Unprotect(protectedBytes, _scope);
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(protectedBytes);
            if (plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    public Task DeleteAsync(SecretReference reference, CancellationToken cancellationToken = default)
    {
        ValidateReference(reference);
        var path = SecretPath(reference);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string SecretPath(SecretReference reference) => Path.Combine(_root, reference.Reference + ".bin");

    private static void ValidateReference(SecretReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        if (!string.Equals(reference.Provider, "Dpapi", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(reference.Provider, "WindowsDpapi", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Secret provider '{reference.Provider}' is not supported by the DPAPI store.");
        }

        if (string.IsNullOrWhiteSpace(reference.Reference) || reference.Reference.Contains("..", StringComparison.Ordinal) ||
            reference.Reference.IndexOfAny(['/', '\\']) >= 0 || Path.IsPathRooted(reference.Reference))
        {
            throw new InvalidOperationException("DPAPI SecretRef must be a safe filename segment.");
        }
    }
}

public sealed class SecretAdministrationService(ISecretStore store, IOperationAuthorizer authorization)
{
    public Task SetAsync(SecretReference reference, string value, CancellationToken cancellationToken = default)
    {
        authorization.Require(SecurityOperation.ManageSecrets, reference.Name);
        return store.SetAsync(reference, value, cancellationToken);
    }

    public Task DeleteAsync(SecretReference reference, CancellationToken cancellationToken = default)
    {
        authorization.Require(SecurityOperation.ManageSecrets, reference.Name);
        return store.DeleteAsync(reference, cancellationToken);
    }
}

public static class SecretRedactor
{
    public static string? Redact(string? text, IEnumerable<string?> secrets)
    {
        if (text is null)
        {
            return null;
        }

        return secrets.Where(secret => !string.IsNullOrWhiteSpace(secret))
            .Aggregate(text, (current, secret) => current.Replace(secret!, "***", StringComparison.OrdinalIgnoreCase));
    }
}

internal static class DpapiNative
{
    private const uint UiForbidden = 0x1;
    private const uint LocalMachine = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    public static byte[] Protect(byte[] value, DpapiScope scope)
    {
        var input = Allocate(value);
        try
        {
            if (!CryptProtectData(ref input, "HardwareCtrlPlatform secret", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    UiForbidden | (scope == DpapiScope.LocalMachine ? LocalMachine : 0), out var output))
            {
                throw new InvalidOperationException($"DPAPI Protect failed: {Marshal.GetLastWin32Error()}");
            }

            try
            {
                return CopyAndFree(output);
            }
            finally
            {
                if (output.Data != IntPtr.Zero)
                {
                    LocalFree(output.Data);
                }
            }
        }
        finally
        {
            Free(input);
        }
    }

    public static byte[] Unprotect(byte[] value, DpapiScope scope)
    {
        var input = Allocate(value);
        try
        {
            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    UiForbidden | (scope == DpapiScope.LocalMachine ? LocalMachine : 0), out var output))
            {
                throw new InvalidOperationException($"DPAPI Unprotect failed: {Marshal.GetLastWin32Error()}");
            }

            try
            {
                return CopyAndFree(output);
            }
            finally
            {
                if (output.Data != IntPtr.Zero)
                {
                    LocalFree(output.Data);
                }
            }
        }
        finally
        {
            Free(input);
        }
    }

    private static DataBlob Allocate(byte[] value)
    {
        var blob = new DataBlob { Length = value.Length, Data = Marshal.AllocHGlobal(value.Length) };
        Marshal.Copy(value, 0, blob.Data, value.Length);
        return blob;
    }

    private static byte[] CopyAndFree(DataBlob blob)
    {
        var value = new byte[blob.Length];
        Marshal.Copy(blob.Data, value, 0, blob.Length);
        return value;
    }

    private static void Free(DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(blob.Data);
        }
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        uint flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
