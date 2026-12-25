using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.Bundle;
using Station.Flow;
using Station.Flow.Contracts;

namespace Station.Security.Tests;

public sealed class SecurityTests
{
    [Fact]
    public void Authorization_OperatorCanRunProductionButCannotShelvePublishOrInstall()
    {
        var path = TempFile("security-audit");
        var policy = new OperationAuthorizationPolicy(new SecurityAuditLog(path), OperatorIdentity.LocalOperator);

        policy.Require(SecurityOperation.ProductionWrite);
        Assert.Throws<OperationAuthorizationException>(() => policy.Require(SecurityOperation.ShelveAlarm));
        Assert.Throws<OperationAuthorizationException>(() => policy.Require(SecurityOperation.PublishBundle));
        Assert.Throws<OperationAuthorizationException>(() => policy.Require(SecurityOperation.InstallDriver));

        var records = File.ReadAllLines(path).Select(line => JsonSerializer.Deserialize<SecurityAuditRecord>(line)!).ToArray();
        Assert.Contains(records, record => record.Operation == SecurityOperation.ProductionWrite && record.Allowed);
        Assert.Contains(records, record => record.Operation == SecurityOperation.ShelveAlarm && !record.Allowed);
        Assert.Contains(records, record => record.Operation == SecurityOperation.PublishBundle && !record.Allowed);
        Assert.Contains(records, record => record.Operation == SecurityOperation.InstallDriver && !record.Allowed);
        Delete(path);
    }

    [Fact]
    public void Authorization_AdminCanPerformHighRiskOperations()
    {
        var path = TempFile("security-admin");
        var policy = new OperationAuthorizationPolicy(new SecurityAuditLog(path), OperatorIdentity.Admin);

        policy.Require(SecurityOperation.ShelveAlarm);
        policy.Require(SecurityOperation.PublishBundle);
        policy.Require(SecurityOperation.ActivateBundle);
        policy.Require(SecurityOperation.RollbackBundle);
        policy.Require(SecurityOperation.InstallDriver);
        policy.Require(SecurityOperation.ManageSecrets);

        Assert.Equal(6, File.ReadAllLines(path).Length);
        Delete(path);
    }

    [Fact]
    public async Task SecretAdministration_RequiresAdmin()
    {
        var root = TempDirectory("secret-admin");
        var store = new DpapiSecretStore(root);
        var reference = new SecretReference("token", "Dpapi", "token");
        var service = new SecretAdministrationService(
            store,
            new OperationAuthorizationPolicy(new SecurityAuditLog(Path.Combine(root, "audit.jsonl")), OperatorIdentity.LocalOperator));

        await Assert.ThrowsAsync<OperationAuthorizationException>(() => service.SetAsync(reference, "secret"));
        Assert.False(File.Exists(Path.Combine(root, "token.bin")));
        Delete(root);
    }

    [Fact]
    public async Task DpapiSecretStore_RoundTripDoesNotWritePlaintext()
    {
        var root = TempDirectory("dpapi");
        try
        {
            var store = new DpapiSecretStore(root);
            var reference = new SecretReference("token", "Dpapi", "udl-token");
            await store.SetAsync(reference, "super-secret");

            var bytes = await File.ReadAllBytesAsync(Path.Combine(root, "udl-token.bin"));
            Assert.DoesNotContain("super-secret", Encoding.UTF8.GetString(bytes));
            Assert.Equal("super-secret", await store.ResolveAsync(reference));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task SecretResolver_EnvironmentProviderEnforcesInstanceBoundaryAndAudit()
    {
        var previous = Environment.GetEnvironmentVariable("UDL_TOKEN");
        var root = TempDirectory("secret-boundary");
        try
        {
            Environment.SetEnvironmentVariable("UDL_TOKEN", "env-secret");
            var resolver = new SecretRefResolver(
                new DpapiSecretStore(root),
                new SecretAccessPolicy(new Dictionary<string, IReadOnlyCollection<string>>
                {
                    ["token"] = ["PM-01"]
                }),
                new SecretAccessAuditLog(Path.Combine(root, "secret-audit.jsonl")));
            var reference = new SecretReference("token", "Environment", "UDL_TOKEN");

            Assert.Equal("env-secret", await resolver.ResolveAsync(reference, "PM-01", OperatorIdentity.Admin));
            await Assert.ThrowsAsync<SecretAccessDeniedException>(() => resolver.ResolveAsync(reference, "TLS-01", OperatorIdentity.Admin));
            var audit = await File.ReadAllTextAsync(Path.Combine(root, "secret-audit.jsonl"));
            Assert.Contains("PM-01", audit);
            Assert.Contains("TLS-01", audit);
            Assert.DoesNotContain("env-secret", audit);
        }
        finally
        {
            Environment.SetEnvironmentVariable("UDL_TOKEN", previous);
            Delete(root);
        }
    }

    [Fact]
    public async Task SecretResolver_DpapiDeniedInstanceDoesNotLeakValue()
    {
        var root = TempDirectory("secret-denied");
        try
        {
            var store = new DpapiSecretStore(root);
            var reference = new SecretReference("token", "Dpapi", "udl-token");
            await store.SetAsync(reference, "super-secret");
            var resolver = new SecretRefResolver(
                store,
                new SecretAccessPolicy(new Dictionary<string, IReadOnlyCollection<string>>
                {
                    ["token"] = ["PM-01"]
                }),
                new SecretAccessAuditLog(Path.Combine(root, "secret-audit.jsonl")));

            await Assert.ThrowsAsync<SecretAccessDeniedException>(() => resolver.ResolveAsync(reference, "TLS-01", OperatorIdentity.Admin));
            var audit = await File.ReadAllTextAsync(Path.Combine(root, "secret-audit.jsonl"));
            Assert.Contains("TLS-01", audit);
            Assert.DoesNotContain("super-secret", audit);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task FlowSecretResolution_RedactsTraceAndAudit()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(FindRepositoryRoot(), "drivers"));
        var instances = new DeviceInstanceRegistry(catalog);
        instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
        var endpoint = new SecretEndpoint();
        var auditor = new InMemoryControlOperationAuditor();
        var runtime = new FlowRuntime(
            new GenericInvoker(instances, new ResourceScheduler(), auditor),
            _ => endpoint);
        var flow = new FlowDefinition(
            "secret-flow",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "set"),
                new FlowNode(
                    "set",
                    FlowNodeKind.Action,
                    DeviceAlias: "METER_A",
                    ActionId: "wavelength.set",
                    InputBindings: [new FlowBinding("wavelengthNm", FlowBindingSource.SecretRef, SourcePath: "udl-token", Conversion: FlowBindingConversion.ToNumber)],
                    NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        var bundle = new StationBundle(
            "ST-01",
            "1.0.0",
            "Secret Flow",
            [new DriverPackageLock("simulator.power-meter", "1.0.0", "0.1", new string('a', 64))],
            [new StationInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0")],
            [flow],
            [new Station.Flow.Contracts.DeviceAliasBinding("METER_A", "PM-01")],
            Secrets: [new SecretReference("udl-token", "Environment", "UDL_TOKEN")]);
        var plan = new FlowCompiler().Compile(bundle, "secret-flow", "1.0.0", (driverId, version) => catalog.GetRequired(driverId, version).Contract.Capabilities);
        var workflow = new FlowStationWorkflow(
            runtime,
            plan,
            secretDefinitions: bundle.SecretDefinitions.ToDictionary(secret => secret.Name),
            secretResolver: new StaticSecretResolver("1550"),
            actor: "tester");

        await workflow.StartAsync();

        var trace = workflow.LastResult!.Trace.Nodes.Single(node => node.NodeId == "set");
        Assert.Equal(FlowRunStatus.Failed, workflow.LastResult.Status);
        Assert.DoesNotContain("1550", trace.InputText);
        Assert.DoesNotContain("1550", trace.ErrorMessage);
        Assert.Contains("***", trace.InputText);
        Assert.Contains("***", trace.ErrorMessage);
        Assert.DoesNotContain("1550", auditor.GetRecent()[0].Message);
        Assert.Equal("tester", auditor.GetRecent()[0].Actor);
        Assert.Equal(1550, endpoint.Request!.Arguments.GetProperty("wavelengthNm").GetDouble());
        Assert.DoesNotContain("1550", JsonSerializer.Serialize(endpoint.Request.Context, FlowJson.Options));
    }

    [Fact]
    public void PackageTrust_AllowListAcceptsPinnedHashAndRejectsTamper()
    {
        var root = TempDirectory("package-allowlist");
        try
        {
            var package = CopyPackage(root, "Simulator.PowerMeter");
            var hash = DriverPackageTrustPolicy.DescriptorHash(package.ManifestPath, package.CapabilitiesPath);
            var policy = new DriverPackageTrustPolicy(new PackageTrustOptions(
                PackageTrustMode.AllowList,
                new Dictionary<string, IReadOnlyCollection<string>>
                {
                    ["simulator.power-meter@1.0.0"] = [hash]
                }));
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(root, "Packages"), policy);
            Assert.Equal(1, catalog.Count);

            File.AppendAllText(package.CapabilitiesPath, " ");
            var tampered = new DriverPackageCatalog();
            Assert.Throws<ContractValidationException>(() => tampered.Scan(Path.Combine(root, "Packages"), policy));
            Assert.Equal(0, tampered.Count);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public void PackageTrust_RequireSignatureAcceptsTrustedSignerAndRejectsBadSignature()
    {
        var root = TempDirectory("package-signature");
        try
        {
            var package = CopyPackage(root, "Simulator.PowerMeter");
            var hash = DriverPackageTrustPolicy.DescriptorHash(package.ManifestPath, package.CapabilitiesPath);
            using var rsa = RSA.Create(2048);
            var signature = new BundleSignatureFile(
                "RSA-SHA256",
                "test-signer",
                hash,
                Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(hash), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
            File.WriteAllText(Path.Combine(package.Directory, "signature.json"), JsonSerializer.Serialize(signature));
            var policy = new DriverPackageTrustPolicy(new PackageTrustOptions(
                PackageTrustMode.RequireSignature,
                TrustedPublicKeys: new Dictionary<string, string> { ["test-signer"] = rsa.ExportSubjectPublicKeyInfoPem() }));
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(root, "Packages"), policy);
            Assert.Equal(1, catalog.Count);

            File.WriteAllText(Path.Combine(package.Directory, "signature.json"), JsonSerializer.Serialize(signature with { SignatureBase64 = "AAECAw==" }));
            var rejected = new DriverPackageCatalog();
            Assert.Throws<ContractValidationException>(() => rejected.Scan(Path.Combine(root, "Packages"), policy));
            Assert.Equal(0, rejected.Count);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public void PackageTrust_ScanFailureDoesNotPartiallyRegister()
    {
        var root = TempDirectory("package-partial");
        try
        {
            _ = CopyPackage(root, "Simulator.PowerMeter");
            var native = CopyPackage(root, "Native.InlinePowerMeter");
            File.AppendAllText(native.CapabilitiesPath, " ");
            var policy = new DriverPackageTrustPolicy(new PackageTrustOptions(PackageTrustMode.AllowList, new Dictionary<string, IReadOnlyCollection<string>>
            {
                ["simulator.power-meter@1.0.0"] = [DriverPackageTrustPolicy.DescriptorHash(
                    Path.Combine(FindRepositoryRoot(), "drivers", "Simulator.PowerMeter", "Simulator.PowerMeter.Driver.manifest.json"),
                    Path.Combine(FindRepositoryRoot(), "drivers", "Simulator.PowerMeter", "capabilities.json"))],
                ["native.inline-power-meter@1.0.0"] = ["not-the-current-hash"]
            }));
            var catalog = new DriverPackageCatalog();

            Assert.Throws<ContractValidationException>(() => catalog.Scan(Path.Combine(root, "Packages"), policy));
            Assert.Equal(0, catalog.Count);
            Assert.Empty(catalog.Packages);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task BundleTrust_UnsignedActivationIsRejectedSignedActivationWorks()
    {
        var root = TempDirectory("bundle-signature");
        try
        {
            using var rsa = RSA.Create(2048);
            var store = new StationBundleFileStore(
                Path.Combine(root, "bundles"),
                bundleTrust: new StationBundleTrustPolicy(new PackageTrustOptions(
                    PackageTrustMode.RequireSignature,
                    TrustedPublicKeys: new Dictionary<string, string> { ["station-signer"] = rsa.ExportSubjectPublicKeyInfoPem() })));
            var bundle = SampleBundle();
            await store.PublishAsync(bundle, Resolve, "tester");
            await Assert.ThrowsAsync<PackageTrustException>(() => store.ActivateAsync("ST-01", "1.0.0", "tester"));

            var bundlePath = Path.Combine(root, "bundles", "ST-01", "versions", "1.0.0", "station-bundle.json");
            var signature = StationBundleSigner.Sign(await File.ReadAllTextAsync(bundlePath), "station-signer", rsa);
            await File.WriteAllTextAsync(
                Path.Combine(root, "bundles", "ST-01", "versions", "1.0.0", "bundle-signature.json"),
                JsonSerializer.Serialize(signature));
            await store.ActivateAsync("ST-01", "1.0.0", "tester");
            Assert.Equal("1.0.0", (await store.GetActiveReleaseAsync("ST-01"))!.Version);
        }
        finally
        {
            Delete(root);
        }
    }

    private static StationBundle SampleBundle()
    {
        var flow = new FlowDefinition(
            "station-power",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "read"),
                new FlowNode(
                    "read",
                    FlowNodeKind.Action,
                    DeviceAlias: "METER_A",
                    ActionId: "power.read",
                    InputBindings: [new FlowBinding("channel", FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(0))],
                    OutputBindings: new Dictionary<string, string> { ["value"] = "powerValue" },
                    NextNodeId: "set"),
                new FlowNode(
                    "set",
                    FlowNodeKind.Action,
                    DeviceAlias: "METER_A",
                    ActionId: "wavelength.set",
                    InputBindings: [new FlowBinding("wavelengthNm", FlowBindingSource.Recipe, SourcePath: "wavelengthNm")],
                    NextNodeId: "laser"),
                new FlowNode(
                    "laser",
                    FlowNodeKind.Action,
                    DeviceAlias: "LASER_A",
                    ActionId: "output.set",
                    InputBindings: [new FlowBinding("enabled", FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(true))],
                    NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        return new StationBundle(
            "ST-01",
            "1.0.0",
            "Security Bundle",
            [
                new DriverPackageLock("simulator.power-meter", "1.0.0", "0.1", new string('a', 64)),
                new DriverPackageLock("simulator.laser-source", "1.0.0", "0.1", new string('b', 64))
            ],
            [
                new StationInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"),
                new StationInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0")
            ],
            [flow],
            [new Station.Flow.Contracts.DeviceAliasBinding("METER_A", "PM-01"), new Station.Flow.Contracts.DeviceAliasBinding("LASER_A", "TLS-01")],
            [new StationTagDefinition("PM-01.Power", "power.reading")],
            [new AlarmRuleDefinition("PowerHigh", "PM-01.Power", AlarmRuleKind.Threshold, AlarmRuleComparator.Above, High: -15)],
            [new RecipeDefinition(
                "default",
                "1.0.0",
                new Dictionary<string, ValueSchema> { ["wavelengthNm"] = new(SchemaType.Number, Unit: "nm") },
                new Dictionary<string, JsonElement?> { ["wavelengthNm"] = JsonSerializer.SerializeToElement(1550) })],
            [new ViewDefinition("main", "flow", "Main")],
            [new SecretReference("udl-token", "Environment", "UDL_TOKEN")]);
    }

    private static DriverCapabilityDocument? Resolve(string driverId, string version)
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(FindRepositoryRoot(), "drivers"));
        return catalog.GetRequired(driverId, version).Contract.Capabilities;
    }

    private static (string Directory, string ManifestPath, string CapabilitiesPath) CopyPackage(string root, string packageName)
    {
        var source = Path.Combine(FindRepositoryRoot(), "drivers", packageName);
        var directory = Path.Combine(root, "Packages", packageName);
        Directory.CreateDirectory(directory);
        var manifestName = Directory.GetFiles(source, "*.manifest.json").Single();
        var manifestPath = Path.Combine(directory, Path.GetFileName(manifestName));
        var capabilitiesPath = Path.Combine(directory, "capabilities.json");
        File.Copy(manifestName, manifestPath);
        File.Copy(Path.Combine(source, "capabilities.json"), capabilitiesPath);
        return (directory, manifestPath, capabilitiesPath);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HardwareCtrlTool.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static string TempDirectory(string prefix) => Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));

    private static string TempFile(string prefix)
    {
        var path = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
        else if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private sealed class StaticSecretResolver(string value) : ISecretResolver
    {
        public Task<string> ResolveAsync(SecretReference reference, string instanceId, OperatorIdentity actor, CancellationToken cancellationToken = default) =>
            Task.FromResult(value);
    }

    private sealed class SecretEndpoint : IDriverEndpoint
    {
        public InvokeRequest? Request { get; private set; }
        public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken) => Task.FromResult(DriverLifecycleResult.Connected());
        public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken) => Task.FromResult(DriverLifecycleResult.Disconnected());
        public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) => Task.FromResult(new DriverHealthSnapshot(DeviceInstanceState.Online, true, "ok", DateTimeOffset.UtcNow));
        public Task<InvocationResult> InvokeAsync(InvokeRequest request, DeviceInstance instance, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(InvocationResult.Failed(
                request.RequestId,
                new InvocationError(InvocationErrorCode.DriverError, "bad 1550"),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));
        }
        public Task<InvocationResult> CancelAsync(CancelInvocationRequest request, DeviceInstance instance, CancellationToken cancellationToken) => Task.FromResult(InvocationResult.Cancelled(request.RequestId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
        public async IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(DeviceInstance instance, IReadOnlyCollection<string> eventIds, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
