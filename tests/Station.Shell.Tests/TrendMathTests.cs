using System.Windows;
using Station.Shell;

namespace Station.Shell.Tests;

public sealed class TrendMathTests
{
    [Fact]
    public void Project_empty_returns_no_points()
    {
        var points = TrendMath.Project(Array.Empty<double>(), 200, 100);

        Assert.Empty(points);
    }

    [Fact]
    public void Project_zero_size_returns_no_points()
    {
        var points = TrendMath.Project(new[] { 1.0, 2.0 }, 0, 0);

        Assert.Empty(points);
    }

    [Fact]
    public void Project_spreads_values_across_full_width()
    {
        var points = TrendMath.Project(new[] { 0.0, 5.0, 10.0 }, 200, 100);

        Assert.Equal(3, points.Count);
        Assert.Equal(0, points[0].X, 5);
        Assert.Equal(100, points[1].X, 5);
        Assert.Equal(200, points[2].X, 5);
    }

    [Fact]
    public void Project_higher_value_is_higher_on_screen()
    {
        var points = TrendMath.Project(new[] { 1.0, 9.0 }, 100, 100);

        // Y axis is inverted (screen origin is top-left).
        Assert.True(points[1].Y < points[0].Y);
    }

    [Fact]
    public void Project_flat_line_stays_inside_bounds()
    {
        var points = TrendMath.Project(new[] { 5.0, 5.0, 5.0 }, 100, 100);

        Assert.All(points, p =>
        {
            Assert.True(p.Y > 0);
            Assert.True(p.Y < 100);
        });
    }

    [Fact]
    public void Project_single_value_is_centered()
    {
        var points = TrendMath.Project(new[] { 3.0 }, 100, 100);

        var point = Assert.Single(points);
        Assert.Equal(50, point.X, 5);
        Assert.True(point.Y > 0);
        Assert.True(point.Y < 100);
    }

    [Fact]
    public void Project_extremes_never_touch_border()
    {
        var points = TrendMath.Project(new[] { 0.0, 100.0 }, 100, 100);

        Assert.All(points, p =>
        {
            Assert.True(p.Y > 0);
            Assert.True(p.Y < 100);
        });
    }

    [Fact]
    public void MinMax_finds_extremes()
    {
        var (min, max) = TrendMath.MinMax(new[] { 7.0, -2.5, 3.0 });

        Assert.Equal(-2.5, min);
        Assert.Equal(7.0, max);
    }

    [Fact]
    public void Headroom_never_zero_for_flat_signal()
    {
        Assert.True(TrendMath.Headroom(4.0, 4.0) > 0);
    }
}
