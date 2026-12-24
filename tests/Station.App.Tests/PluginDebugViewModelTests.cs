using System.IO;
using System.Text.Json;
using Device.Contracts.Tags;
using Device.Plugin.Contracts;
using Device.Tags;
using Microsoft.Extensions.Configuration;
using Station.Alarms;
using Station.App.Plugin;
using Station.App.ViewModels;

namespace Station.App.Tests;

public sealed class PluginDebugViewModelTests
{
    [Fact]
    public async Task DynamicModel_BuildsActionsPropertiesAndArguments()
    {
        await using var host = await StartHostAsync();
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        Assert.Equal(2, viewModel.Actions.Count);
        Assert.Equal(2, viewModel.Properties.Count);
        Assert.NotEmpty(viewModel.DriverOptions);
        Assert.NotEmpty(viewModel.DriverText);
        Assert.NotEmpty(viewModel.ConnectionText);
        Assert.Equal("power.read", viewModel.SelectedAction!.Descriptor.Id);
        var channel = Assert.Single(viewModel.Arguments);
        Assert.Equal("channel", channel.Name);
        Assert.True(channel.Required);
        Assert.True(channel.Include);

        viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "wavelength.set");
        var wavelength = Assert.Single(viewModel.Arguments);
        Assert.Equal("wavelengthNm", wavelength.Name);
        Assert.Contains("nm", wavelength.UnitText);
    }

    [Fact]
    public async Task ActionAndPropertyCommands_ControlRealExternalDriver()
    {
        await using var host = await StartHostAsync();
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        await viewModel.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal("Succeeded", viewModel.StatusText);
        Assert.Contains("-10", viewModel.OutputText);

        viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "wavelength.set");
        viewModel.Arguments[0].Value = "1551";
        await viewModel.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal("Succeeded", viewModel.StatusText);

        var property = viewModel.Properties.Single(item => item.Descriptor.Id == "wavelength.setting");
        await viewModel.ReadPropertyCommand.ExecuteAsync(property);
        Assert.Equal("1551", property.ValueText);

        property.ValueText = "1552";
        await viewModel.WritePropertyCommand.ExecuteAsync(property);
        Assert.Equal("Succeeded", viewModel.StatusText);
        await viewModel.ReadPropertyCommand.ExecuteAsync(property);
        Assert.Equal("1552", property.ValueText);
    }

    [Fact]
    public async Task EventWatch_ReceivesRealHealthEvent()
    {
        await using var host = await StartHostAsync();
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        viewModel.StartEventsCommand.Execute(null);
        await WaitUntilAsync(() => viewModel.EventLog.Count > 0, TimeSpan.FromSeconds(3));

        Assert.Contains("health.changed", viewModel.EventLog[0]);
        Assert.Contains("online", viewModel.EventLog[0]);
        viewModel.StopEventsCommand.Execute(null);
    }

    [Fact]
    public async Task DynamicModel_LaserSourceSupportsBooleanAndNumericArguments()
    {
        await using var host = await StartHostAsync("simulator.laser-source", "TLS-01");
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "output.set");
        var enabled = Assert.Single(viewModel.Arguments);
        Assert.Equal("enabled", enabled.Name);
        Assert.Equal(SchemaType.Boolean, enabled.Schema.Type);
        enabled.Value = "true";
        await viewModel.ExecuteCommand.ExecuteAsync(null);

        Assert.Equal("Succeeded", viewModel.StatusText);
        var property = viewModel.Properties.Single(item => item.Descriptor.Id == "output.current");
        await viewModel.ReadPropertyCommand.ExecuteAsync(property);
        Assert.Equal("true", property.ValueText);
    }

    [Fact]
    public async Task DynamicModel_OpticalSwitchBuildsTwoPortArguments()
    {
        await using var host = await StartHostAsync("simulator.optical-switch", "OSW-01");
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "path.switch");
        Assert.Equal(2, viewModel.Arguments.Count);
        viewModel.Arguments[0].Value = "1";
        viewModel.Arguments[1].Value = "2";
        await viewModel.ExecuteCommand.ExecuteAsync(null);

        Assert.Equal("Succeeded", viewModel.StatusText);
        var property = viewModel.Properties.Single(item => item.Descriptor.Id == "path.current");
        await viewModel.ReadPropertyCommand.ExecuteAsync(property);
        Assert.Contains("2", property.ValueText);
    }

    [Fact]
    public async Task DynamicModel_NativeInlineDriverUsesSamePanel()
    {
        await using var host = await StartHostAsync("native.inline-power-meter", "NATIVE-PM-01");
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        await viewModel.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal("Failed", viewModel.StatusText);
        Assert.Contains("not connected", viewModel.OutputText);

        await viewModel.ConnectCommand.ExecuteAsync(null);
        await viewModel.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal("Succeeded", viewModel.StatusText);
        Assert.Contains("-11", viewModel.OutputText);

        viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "wavelength.set");
        viewModel.Arguments[0].Value = "1551";
        await viewModel.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal("Succeeded", viewModel.StatusText);

        var property = viewModel.Properties.Single(item => item.Descriptor.Id == "wavelength.setting");
        await viewModel.ReadPropertyCommand.ExecuteAsync(property);
        Assert.Equal("1551", property.ValueText);
    }

    [Fact]
    public async Task DynamicModel_UdlStubPowerMeterUsesSamePanel()
    {
        var previous = Environment.GetEnvironmentVariable("UDL_BACKEND");
        Environment.SetEnvironmentVariable("UDL_BACKEND", "stub");
        try
        {
            await using var host = await StartHostAsync("udl.optical", "PM-UDL");
            using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

            await viewModel.ConnectCommand.ExecuteAsync(null);
            viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "power.read");
            await viewModel.ExecuteCommand.ExecuteAsync(null);
            Assert.Equal("Succeeded", viewModel.StatusText);
            Assert.Contains("-10", viewModel.OutputText);

            viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "wavelength.set");
            viewModel.Arguments[0].Value = "1551";
            await viewModel.ExecuteCommand.ExecuteAsync(null);
            Assert.Equal("Succeeded", viewModel.StatusText);

            var property = viewModel.Properties.Single(item => item.Descriptor.Id == "wavelength.setting");
            await viewModel.ReadPropertyCommand.ExecuteAsync(property);
            Assert.Equal("1551", property.ValueText);
        }
        finally
        {
            Environment.SetEnvironmentVariable("UDL_BACKEND", previous);
        }
    }

    [Fact]
    public async Task SearchText_FiltersActionsAndProperties()
    {
        await using var host = await StartHostAsync();
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        viewModel.SearchText = "wavelength";

        Assert.Contains(viewModel.Actions, action => action.Descriptor.Id == "wavelength.set");
        Assert.DoesNotContain(viewModel.Actions, action => action.Descriptor.Id == "power.read");
        Assert.Contains(viewModel.Properties, property => property.Descriptor.Id == "wavelength.setting");
        viewModel.SearchText = string.Empty;
        Assert.Equal(2, viewModel.Actions.Count);
    }

    [Fact]
    public async Task InvalidArgument_IsBlockedBeforeInvocationAndShownInline()
    {
        await using var host = await StartHostAsync();
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);
        viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "wavelength.set");
        viewModel.Arguments[0].Value = "0";

        await viewModel.ExecuteCommand.ExecuteAsync(null);

        Assert.Equal("Invalid arguments", viewModel.StatusText);
        Assert.True(viewModel.HasArgumentErrors);
        Assert.True(viewModel.Arguments[0].HasError);
        Assert.Empty(viewModel.ExecutionHistory);
    }

    [Fact]
    public async Task ExecuteAndReadProperty_RecordHistoryAndGoodNumericTrend()
    {
        await using var host = await StartHostAsync();
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);

        await viewModel.ExecuteCommand.ExecuteAsync(null);
        var property = viewModel.Properties.Single(item => item.Descriptor.Id == "power.reading");
        await viewModel.ReadPropertyCommand.ExecuteAsync(property);

        Assert.Equal("Succeeded", viewModel.StatusText);
        Assert.Equal(2, viewModel.ExecutionHistory.Count);
        Assert.Equal("power.read", viewModel.ExecutionHistory[1].Operation);
        Assert.Equal(TagQuality.Good, property.Quality);
        Assert.True(property.Samples.Count > 0);
        Assert.Contains(viewModel.AuditLog, line => line.Contains("power.read"));
    }

    [Fact]
    public async Task ApplyDriver_RebuildsCapabilitiesForAnotherDriver()
    {
        await using var host = await StartHostAsync();
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);
        viewModel.SelectedDriver = viewModel.DriverOptions.Single(option => option.DriverId == "simulator.laser-source");

        await viewModel.ApplyDriverCommand.ExecuteAsync(null);

        Assert.Contains("simulator.laser-source", viewModel.DriverText);
        Assert.Contains("TLS-01", viewModel.DriverText);
        Assert.Contains(viewModel.Actions, action => action.Descriptor.Id == "output.set");
        viewModel.SelectedAction = viewModel.Actions.Single(action => action.Descriptor.Id == "output.set");
        viewModel.Arguments[0].Value = "true";
        await viewModel.ExecuteCommand.ExecuteAsync(null);
        Assert.Equal("Succeeded", viewModel.StatusText);
    }

    [Fact]
    public async Task DiagnosticsExport_ContainsAlarmAuditAndNoSecrets()
    {
        var store = new InMemoryTagStore();
        var alarms = new AlarmEngine(store, new[]
        {
            new AlarmDefinition
            {
                AlarmId = "PowerHigh",
                SourceTagId = "PM-01.Power",
                Kind = AlarmKind.Threshold,
                Comparator = AlarmComparator.Above,
                High = -15,
                Latching = false
            }
        });
        await using var host = await StartHostAsync(
            alarmEngine: alarms,
            tagStore: store,
            includeTagBridge: true);
        using var viewModel = new PluginDebugViewModel(host, startHeartbeatTimer: false);
        await viewModel.ExecuteCommand.ExecuteAsync(null);
        var property = viewModel.Properties.Single(item => item.Descriptor.Id == "power.reading");
        await viewModel.ReadPropertyCommand.ExecuteAsync(property);
        Assert.Contains(viewModel.AlarmLog, line => line.Contains("PowerHigh"));

        var directory = Path.Combine(Path.GetTempPath(), "ui002-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = await PluginDebugSessionExporter.ExportAsync(
                host,
                viewModel.ExecutionHistory,
                viewModel.EventLog,
                viewModel.Properties,
                viewModel.AlarmLog,
                directory);
            var json = File.ReadAllText(path);
            using var document = JsonDocument.Parse(json);

            Assert.Contains("PowerHigh", json);
            Assert.Contains("power.read", json);
            Assert.Contains("secretsIncluded", json);
            Assert.DoesNotContain("secret-value", json);
            Assert.False(document.RootElement.GetProperty("secretsIncluded").GetBoolean());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static async Task<PluginRuntimeHost> StartHostAsync(
        string driverId = "simulator.power-meter",
        string instanceId = "PM-01",
        IAlarmEngine? alarmEngine = null,
        ITagStore? tagStore = null,
        bool includeTagBridge = false)
    {
        var packageRoot = Path.Combine(FindRepositoryRoot(), "drivers");
        var values = new Dictionary<string, string?>
        {
            ["Plugin:PackageRoot"] = packageRoot,
            ["Plugin:DriverId"] = driverId,
            ["Plugin:DriverVersion"] = "1.0.0",
            ["Plugin:InstanceId"] = instanceId,
            ["Plugin:StartupTimeoutMs"] = "5000",
            ["Plugin:HeartbeatIntervalMs"] = "500"
        };
        if (includeTagBridge)
        {
            values["Plugin:Tags:0:TagId"] = "PM-01.Power";
            values["Plugin:Tags:0:PropertyId"] = "power.reading";
            values["Plugin:Tags:0:Access"] = "Read";
            values["Plugin:Tags:0:PeriodMs"] = "100";
            values["Plugin:Tags:0:StaleAfterMs"] = "500";
            values["Plugin:Tags:0:Unit"] = "dBm";
            values["Plugin:Tags:0:ValuePath"] = "value";
            values["Plugin:Tags:0:SupersedeLegacy"] = "true";
            values["Plugin:Events:0:TagId"] = "PM-01.State";
            values["Plugin:Events:0:EventId"] = "health.changed";
            values["Plugin:Events:0:ValuePath"] = "state";
            values["Plugin:Events:0:SupersedeLegacy"] = "true";
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var host = new PluginRuntimeHost(configuration, tagStore, alarmEngine);
        await host.StartAsync();
        return host;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var started = DateTimeOffset.UtcNow;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow - started > timeout)
            {
                throw new TimeoutException("Condition was not satisfied before timeout.");
            }

            await Task.Delay(20);
        }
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
}
