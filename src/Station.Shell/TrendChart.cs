using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Station.Shell;

/// <summary>
/// Lightweight trend chart (趋势图): renders a rolling window of numeric samples as a
/// polyline, auto-scaled to min/max. BCL / WPF only — no external chart dependency.
/// Bind <see cref="Values"/> to e.g. an ObservableCollection<double> ring buffer.
/// </summary>
[TemplatePart(Name = PartLine, Type = typeof(Polyline))]
[TemplatePart(Name = PartMinText, Type = typeof(TextBlock))]
[TemplatePart(Name = PartMaxText, Type = typeof(TextBlock))]
[TemplatePart(Name = PartEmptyText, Type = typeof(TextBlock))]
public sealed class TrendChart : Control
{
    private const string PartLine = "PART_Line";
    private const string PartMinText = "PART_MinText";
    private const string PartMaxText = "PART_MaxText";
    private const string PartEmptyText = "PART_EmptyText";

    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(IEnumerable),
        typeof(TrendChart),
        new PropertyMetadata(null, OnValuesChanged));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit),
        typeof(string),
        typeof(TrendChart),
        new PropertyMetadata(string.Empty));

    private Polyline? _line;
    private TextBlock? _minText;
    private TextBlock? _maxText;
    private TextBlock? _emptyText;
    private INotifyCollectionChanged? _observed;

    static TrendChart()
    {
        DefaultStyleKeyProperty.OverrideMetadata(
            typeof(TrendChart),
            new FrameworkPropertyMetadata(typeof(TrendChart)));
    }

    public IEnumerable? Values
    {
        get => (IEnumerable?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    /// <summary>Optional unit appended to the Y range label (e.g. "dBm").</summary>
    public string Unit
    {
        get => (string)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _line = GetTemplateChild(PartLine) as Polyline;
        _minText = GetTemplateChild(PartMinText) as TextBlock;
        _maxText = GetTemplateChild(PartMaxText) as TextBlock;
        _emptyText = GetTemplateChild(PartEmptyText) as TextBlock;
        Redraw();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Redraw();
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (TrendChart)d;
        if (chart._observed is not null)
        {
            chart._observed.CollectionChanged -= chart.OnCollectionChanged;
            chart._observed = null;
        }

        if (e.NewValue is INotifyCollectionChanged observable)
        {
            chart._observed = observable;
            observable.CollectionChanged += chart.OnCollectionChanged;
        }

        chart.Redraw();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        if (_line is null)
        {
            return;
        }

        var values = ReadValues();
        var hasData = values.Count > 0;
        if (_emptyText is not null)
        {
            _emptyText.Visibility = hasData ? Visibility.Collapsed : Visibility.Visible;
        }

        if (!hasData)
        {
            _line.Points = new PointCollection();
            _minText?.SetValue(TextBlock.TextProperty, "");
            _maxText?.SetValue(TextBlock.TextProperty, "");
            return;
        }

        _line.Points = TrendMath.Project(values, ActualWidth, ActualHeight);
        var (min, max) = TrendMath.MinMax(values);
        var unit = string.IsNullOrEmpty(Unit) ? "" : $" {Unit}";
        if (_minText is not null)
        {
            _minText.Text = $"{min:G4}{unit}";
        }

        if (_maxText is not null)
        {
            _maxText.Text = $"{max:G4}{unit}";
        }
    }

    private List<double> ReadValues()
    {
        var result = new List<double>();
        if (Values is not null)
        {
            foreach (var item in Values)
            {
                if (item is double d)
                {
                    result.Add(d);
                }
            }
        }

        return result;
    }
}
