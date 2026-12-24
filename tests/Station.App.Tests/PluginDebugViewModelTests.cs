using System.IO;
using Device.Plugin.Contracts;
using Microsoft.Extensions.Configuration;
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

    private static async Task<PluginRuntimeHost> StartHostAsync(
        string driverId = "simulator.power-meter",
        string instanceId = "PM-01")
    {
        var packageRoot = Path.Combine(FindRepositoryRoot(), "drivers");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Plugin:PackageRoot"] = packageRoot,
                ["Plugin:DriverId"] = driverId,
                ["Plugin:DriverVersion"] = "1.0.0",
                ["Plugin:InstanceId"] = instanceId,
                ["Plugin:StartupTimeoutMs"] = "5000",
                ["Plugin:HeartbeatIntervalMs"] = "100"
            })
            .Build();
        var host = new PluginRuntimeHost(configuration);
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
