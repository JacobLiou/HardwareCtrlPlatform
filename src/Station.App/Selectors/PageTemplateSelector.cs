using System.Windows;
using System.Windows.Controls;
using Station.App.ViewModels;

namespace Station.App.Selectors;

public sealed class PageTemplateSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not StationPage page)
        {
            return base.SelectTemplate(item, container);
        }

        var key = page switch
        {
            StationPage.Production => "ProductionPageTemplate",
            StationPage.Studio => "StudioPageTemplate",
            StationPage.Devices => "DevicesPageTemplate",
            StationPage.PluginDebug => "PluginDebugPageTemplate",
            StationPage.Sessions => "SessionsPageTemplate",
            _ => "StationPageTemplate"
        };
        if (container is FrameworkElement element && element.TryFindResource(key) is DataTemplate template)
        {
            return template;
        }

        return System.Windows.Application.Current?.TryFindResource(key) as DataTemplate;
    }
}
