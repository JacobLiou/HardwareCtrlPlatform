using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using Station.App.Selectors;
using Station.App.ViewModels;

namespace Station.App.Tests;

public sealed class AppShellDesignTests
{
    [Fact]
    public void MainShellNavigation_SelectsAllWorkspaces()
    {
        var shell = new MainShellViewModel(null!, null!, null!);

        Assert.Equal(StationPage.Station, shell.SelectedPage);
        shell.SelectedNavigation = shell.NavigationItems.Single(item => item.Page == StationPage.PluginDebug);
        Assert.Equal(StationPage.PluginDebug, shell.SelectedPage);
        shell.SelectedNavigation = shell.NavigationItems.Single(item => item.Page == StationPage.Sessions);
        Assert.Equal(StationPage.Sessions, shell.SelectedPage);
        Assert.Equal(6, shell.NavigationItems.Count);
        shell.SelectedNavigation = shell.NavigationItems.Single(item => item.Page == StationPage.Production);
        Assert.Equal(StationPage.Production, shell.SelectedPage);
        shell.SelectedNavigation = shell.NavigationItems.Single(item => item.Page == StationPage.Studio);
        Assert.Equal(StationPage.Studio, shell.SelectedPage);
    }

    [Fact]
    public void DesignSystem_ContainsCoreTokensAndTemplates()
    {
        var document = XDocument.Load(Path.Combine(FindRepositoryRoot(), "src", "Station.App", "Themes", "DesignSystem.xaml"));
        var keys = document.Descendants()
            .Select(element => element.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}Key")?.Value)
            .Where(key => key is not null)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var key in new[]
        {
            "PrimaryBrush", "AppBackgroundBrush", "SurfaceBrush", "TextPrimaryBrush",
            "CardBorder", "SecondaryButton", "TitleText", "MonoText", "NavigationBorder", "DiagnosticsBorder"
        })
        {
            Assert.Contains(key, keys);
        }
    }

    [Fact]
    public void MainWindow_UsesShellLayoutAndAllPageTemplates()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "Station.App", "MainWindow.xaml"));

        Assert.Contains("DiagnosticsPanel", xaml);
        Assert.Contains("PageTemplateSelector", xaml);
        Assert.Contains("PluginDebugPageTemplate", xaml);
        Assert.Contains("DataContext.PluginDebug, RelativeSource={RelativeSource AncestorType=ContentControl}", xaml);
        Assert.Contains("DevicesPageTemplate", xaml);
        Assert.Contains("SessionsPageTemplate", xaml);
        Assert.Contains("ProductionPageTemplate", xaml);
        Assert.Contains("StudioPageTemplate", xaml);
        Assert.Contains("DataContext.Production, RelativeSource={RelativeSource AncestorType=ContentControl}", xaml);
        Assert.Contains("DataContext.Studio, RelativeSource={RelativeSource AncestorType=ContentControl}", xaml);
        Assert.Contains("MinWidth=\"800\"", xaml);
        Assert.Contains("MinHeight=\"500\"", xaml);
        Assert.Contains("StatusLight", xaml);
        Assert.Contains("ui:NavigationView", xaml);
        Assert.Contains("ui:Card", xaml);
        Assert.Contains("PreviewKeyDown", xaml);
    }

    [Fact]
    public void PageTemplateSelector_ResolvesTemplateFromCurrentResourceTree()
    {
        RunSta(() =>
        {
            var container = new ContentControl();
            var expected = new DataTemplate();
            container.Resources["StationPageTemplate"] = expected;
            var selector = new PageTemplateSelector();

            var actual = selector.SelectTemplate(StationPage.Station, container);

            Assert.Same(expected, actual);
        });
    }

    [Fact]
    public void AppManifest_EnablesPerMonitorDpiAwareness()
    {
        var manifest = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "Station.App", "app.manifest"));
        Assert.Contains("true/pm", manifest);
        Assert.Contains("PerMonitorV2", manifest);
    }

    [Fact]
    public void App_MergesDesignSystemResources()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "Station.App", "App.xaml"));
        Assert.Contains("Themes/DesignSystem.xaml", xaml);
        Assert.Contains("ui:ThemesDictionary", xaml);
        Assert.Contains("ui:ControlsDictionary", xaml);
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            throw error;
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
