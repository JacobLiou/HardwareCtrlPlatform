using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Station.Shell;

/// <summary>
/// Colored status light (状态灯). Bind <see cref="Status"/>; Running pulses,
/// others are steady. Use for station state, step state, tag quality, device health.
/// </summary>
public sealed class StatusLight : Control
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status),
        typeof(ShellStatus),
        typeof(StatusLight),
        new PropertyMetadata(ShellStatus.Neutral));

    static StatusLight()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(StatusLight),
            new FrameworkPropertyMetadata(typeof(StatusLight)));
    }

    public ShellStatus Status
    {
        get => (ShellStatus)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>Current light brush (theme palette), resolved from the visual tree.</summary>
    public Brush StatusBrush => Status switch
    {
        ShellStatus.Running => TryFindResource("ShellStatusRunningBrush") as Brush ?? Brushes.DodgerBlue,
        ShellStatus.Good => TryFindResource("ShellStatusGoodBrush") as Brush ?? Brushes.Green,
        ShellStatus.Warning => TryFindResource("ShellStatusWarningBrush") as Brush ?? Brushes.DarkOrange,
        ShellStatus.Bad => TryFindResource("ShellStatusBadBrush") as Brush ?? Brushes.Red,
        _ => TryFindResource("ShellStatusNeutralBrush") as Brush ?? Brushes.Gray
    };
}
