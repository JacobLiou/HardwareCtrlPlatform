using System.Windows;
using System.Windows.Media;

namespace Station.Shell;

/// <summary>Projection math for <see cref="TrendChart"/> (pure, testable).</summary>
public static class TrendMath
{
    /// <summary>
    /// Projects values (oldest first) onto [0,width]×[0,height]; Y auto-scaled with 10%
    /// headroom so flat lines are not glued to the border. Newest sample is at the right edge.
    /// </summary>
    public static PointCollection Project(IReadOnlyList<double> values, double width, double height)
    {
        var points = new PointCollection();
        if (values.Count == 0 || width <= 0 || height <= 0)
        {
            return points;
        }

        var (min, max) = MinMax(values);
        var yMin = min - Headroom(min, max);
        var yRange = (max + Headroom(min, max)) - yMin;

        for (var i = 0; i < values.Count; i++)
        {
            var x = values.Count == 1 ? width / 2 : width * i / (values.Count - 1);
            var y = height - (values[i] - yMin) / yRange * height;
            points.Add(new Point(x, y));
        }

        return points;
    }

    public static (double Min, double Max) MinMax(IReadOnlyList<double> values)
    {
        var min = double.MaxValue;
        var max = double.MinValue;
        foreach (var value in values)
        {
            if (value < min)
            {
                min = value;
            }

            if (value > max)
            {
                max = value;
            }
        }

        return (min, max);
    }

    /// <summary>Never-zero vertical padding: keeps a constant line visibly centered.</summary>
    public static double Headroom(double min, double max)
    {
        var range = max - min;
        return range > 0
            ? range * 0.1
            : Math.Max(Math.Abs(max) * 0.1, 0.5);
    }

    public static string RangeLabel(double min, double max) => $"{min:G4} … {max:G4}";
}
