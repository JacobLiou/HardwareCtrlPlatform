using System.Windows;
using System.Windows.Input;
using Station.App.ViewModels;
using Wpf.Ui.Controls;

namespace Station.App;

public partial class MainWindow
{
    private readonly MainShellViewModel _shell;
    private bool _diagnosticsVisible = false;

    public MainWindow(MainShellViewModel shell)
    {
        _shell = shell;
        InitializeComponent();
        DataContext = shell;
    }

    private void MainNavigation_SelectionChanged(NavigationView sender, RoutedEventArgs args)
    {
        if (sender.SelectedItem is not NavigationViewItem item || item.TargetPageTag is not string tag)
        {
            return;
        }

        var selected = _shell.NavigationItems.FirstOrDefault(navigation =>
            string.Equals(navigation.Page.ToString(), tag, StringComparison.Ordinal));
        if (selected is not null)
        {
            _shell.SelectedNavigation = selected;
        }
    }

    private void MainWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }

        var index = e.Key switch
        {
            Key.D1 => 0,
            Key.D2 => 1,
            Key.D3 => 2,
            Key.D4 => 3,
            Key.D5 => 4,
            Key.D6 => 5,
            _ => -1
        };
        if (index >= 0 && index < MainNavigation.MenuItems.Count)
        {
            _shell.SelectedNavigation = _shell.NavigationItems[index];
            for (var itemIndex = 0; itemIndex < MainNavigation.MenuItems.Count; itemIndex++)
            {
                if (MainNavigation.MenuItems[itemIndex] is NavigationViewItem item)
                {
                    item.IsActive = itemIndex == index;
                }
            }
            e.Handled = true;
        }
    }

    private void DiagnosticsToggle_Click(object sender, RoutedEventArgs e)
    {
        _diagnosticsVisible = !_diagnosticsVisible;
        DiagnosticsPanel.Height = _diagnosticsVisible ? 180 : 0;
        DiagnosticsPanel.Visibility = _diagnosticsVisible ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsToggle.Content = _diagnosticsVisible ? "Hide diagnostics" : "Show diagnostics";
    }
}
