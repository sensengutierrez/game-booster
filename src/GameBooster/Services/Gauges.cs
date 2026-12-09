using System.Windows;
using System.Windows.Media;

namespace GameBooster.Services;

public static class Gauges
{
    /// <summary>A clockwise arc from 12 o'clock covering the given percent of a circle.</summary>
    public static Geometry Arc(double percent, double cx, double cy, double r)
    {
        var p = Math.Clamp(percent, 0.5, 99.5) / 100.0;
        var angle = p * 2 * Math.PI;
        var fig = new PathFigure { StartPoint = new Point(cx, cy - r), IsClosed = false };
        fig.Segments.Add(new ArcSegment(
            new Point(cx + r * Math.Sin(angle), cy - r * Math.Cos(angle)),
            new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise, true));
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        geo.Freeze();
        return geo;
    }
}
