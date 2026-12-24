using System.Windows;
using Station.App.ViewModels;

namespace Station.App;

public partial class MainWindow
{
    private bool _diagnosticsVisible = true;

    public MainWindow(MainShellViewModel shell)
    {
        InitializeComponent();
        DataContext = shell;
    }

    private void DiagnosticsToggle_Click(object sender, RoutedEventArgs e)
    {
        _diagnosticsVisible = !_diagnosticsVisible;
        DiagnosticsPanel.Height = _diagnosticsVisible ? 180 : 0;
        DiagnosticsPanel.Visibility = _diagnosticsVisible ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsToggle.Content = _diagnosticsVisible ? "Hide diagnostics" : "Show diagnostics";
    }
}
