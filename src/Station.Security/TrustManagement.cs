using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Station.Security;

public enum PackageTrustMode
{
    Disabled,
    AllowList,
    RequireSignature
}

public sealed record PackageTrustOptions(
    PackageTrustMode Mode = PackageTrustMode.Disabled,
    IReadOnlyDictionary<string, IReadOnlyCollection<string>>? AllowedSha256 = null,
    IReadOnlyDictionary<string, string>? TrustedPublicKeys = null)
{
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Hashes => AllowedSha256 ?? new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> PublicKeys => TrustedPublicKeys ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

public sealed record PackageTrustRequest(
    string DriverId,
    string DriverVersion,
    string PackageDirectory,
    string ManifestPath,
    string CapabilitiesPath,
    string DescriptorSha256);

public sealed record StationBundleTrustRequest(
    string StationId,
    string Version,
    string VersionDirectory,
    string BundleJson,
    string BundleSha256);

public sealed record PackageTrustDecision(
    bool Allowed,
    string Reason,
    PackageTrustMode Mode,
    string DescriptorSha256,
    string? SignerId = null);

public sealed class PackageTrustException(string reason) : InvalidOperationException(reason);

public interface IDriverPackageTrustPolicy
{
    PackageTrustDecision Validate(PackageTrustRequest request);
}

public interface IBundleTrustPolicy
{
    PackageTrustDecision Validate(StationBundleTrustRequest request);
}

public sealed class DriverPackageTrustPolicy(PackageTrustOptions options) : IDriverPackageTrustPolicy
{
    public PackageTrustDecision Validate(PackageTrustRequest request)
    {
        var actual = DescriptorHash(request.ManifestPath, request.CapabilitiesPath);
        if (!string.Equals(actual, request.DescriptorSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageTrustException($"Driver package '{request.DriverId}@{request.DriverVersion}' descriptor hash mismatch.");
        }

        return TrustModeEvaluator.Validate(
            options,
            request.DriverId,
            request.DriverVersion,
            actual,
            Path.Combine(request.PackageDirectory, "signature.json"),
            actual);
    }

    public static string DescriptorHash(string manifestPath, string capabilitiesPath) =>
        Hash(File.ReadAllText(manifestPath) + "\n" + File.ReadAllText(capabilitiesPath));

    internal static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

public sealed class StationBundleTrustPolicy(PackageTrustOptions options) : IBundleTrustPolicy
{
    public PackageTrustDecision Validate(StationBundleTrustRequest request)
    {
        var actual = DriverPackageTrustPolicy.Hash(request.BundleJson);
        if (!string.Equals(actual, request.BundleSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageTrustException($"Station Bundle '{request.StationId}@{request.Version}' hash mismatch.");
        }

        return TrustModeEvaluator.Validate(
            options,
            request.StationId,
            request.Version,
            actual,
            Path.Combine(request.VersionDirectory, "bundle-signature.json"),
            request.BundleJson);
    }
}

internal static class TrustModeEvaluator
{
    public static PackageTrustDecision Validate(
        PackageTrustOptions options,
        string id,
        string version,
        string hash,
        string signaturePath,
        string signedContent)
    {
        if (options.Mode == PackageTrustMode.AllowList && options.Hashes.Count == 0)
        {
            throw new PackageTrustException("PackageTrust AllowList mode requires at least one pinned hash.");
        }

        if (options.Mode != PackageTrustMode.Disabled && options.Hashes.Count > 0)
        {
            if (!options.Hashes.TryGetValue($"{id}@{version}", out var hashes) ||
                !hashes.Contains(hash, StringComparer.OrdinalIgnoreCase))
            {
                throw new PackageTrustException($"Hash '{hash}' for '{id}@{version}' is not in the trust allowlist.");
            }
        }

        if (options.Mode == PackageTrustMode.RequireSignature)
        {
            var signer = SignatureSupport.Verify(signaturePath, hash, signedContent, options.PublicKeys);
            return new PackageTrustDecision(true, "Trusted signature verified.", options.Mode, hash, signer);
        }

        return new PackageTrustDecision(true, options.Mode == PackageTrustMode.Disabled
            ? "Development mode: signature trust is disabled; hash integrity was verified."
            : "Allowlisted hash verified.", options.Mode, hash);
    }
}

public sealed record BundleSignatureFile(
    string Algorithm,
    string SignerId,
    string Sha256,
    string SignatureBase64);

public static class StationBundleSigner
{
    public static BundleSignatureFile Sign(string bundleJson, string signerId, RSA privateKey)
    {
        var hash = DriverPackageTrustPolicy.Hash(bundleJson);
        var signature = privateKey.SignData(
            Encoding.UTF8.GetBytes(bundleJson),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        return new BundleSignatureFile("RSA-SHA256", signerId, hash, Convert.ToBase64String(signature));
    }
}

internal static class SignatureSupport
{
    public static string Verify(
        string signaturePath,
        string expectedHash,
        string signedContent,
        IReadOnlyDictionary<string, string> trustedPublicKeys)
    {
        if (!File.Exists(signaturePath))
        {
            throw new PackageTrustException($"Required signature file was not found: {signaturePath}");
        }

        var signature = JsonSerializer.Deserialize<BundleSignatureFile>(
            File.ReadAllText(signaturePath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new PackageTrustException("Signature file is empty.");
        if (!string.Equals(signature.Algorithm, "RSA-SHA256", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(signature.Sha256, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageTrustException("Signature algorithm or content hash does not match the trusted package.");
        }

        if (!trustedPublicKeys.TryGetValue(signature.SignerId, out var publicKeyPem))
        {
            throw new PackageTrustException($"Signer '{signature.SignerId}' is not trusted.");
        }

        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKeyPem);
        var valid = rsa.VerifyData(
            Encoding.UTF8.GetBytes(signedContent),
            Convert.FromBase64String(signature.SignatureBase64),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        if (!valid)
        {
            throw new PackageTrustException("RSA-SHA256 signature verification failed.");
        }

        return signature.SignerId;
    }
}
