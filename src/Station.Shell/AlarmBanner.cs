using System.Windows;
using System.Windows.Controls;

namespace Station.Shell;

/// <summary>
/// Alarm banner (报警条). Shows <see cref="Message"/> with a severity color; collapses
/// when the message is empty. Use for Fault text, interlock rejections, and future alarms.
/// </summary>
public sealed class AlarmBanner : Control
{
    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity),
        typeof(AlarmSeverity),
        typeof(AlarmBanner),
        new PropertyMetadata(AlarmSeverity.Info));

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message),
        typeof(string),
        typeof(AlarmBanner),
        new PropertyMetadata(string.Empty));

    static AlarmBanner()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(AlarmBanner),
            new FrameworkPropertyMetadata(typeof(AlarmBanner)));
    }

    public AlarmSeverity Severity
    {
        get => (AlarmSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }
}
