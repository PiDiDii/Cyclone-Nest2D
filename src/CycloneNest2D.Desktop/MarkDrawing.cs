using System.Windows;
using System.Windows.Media;
using CycloneNest2D.Core;

namespace CycloneNest2D.Desktop;

internal static class MarkDrawing
{
    public static Geometry Build(IReadOnlyList<Seg> marks)
    {
        var paths = new GeometryGroup();
        var segments = new StreamGeometry();
        using (var drawing = segments.Open())
        {
            foreach (var mark in marks)
            {
                switch (mark)
                {
                    case LineSeg line:
                        drawing.BeginFigure(new Point(line.X1, line.Y1), false, false);
                        drawing.LineTo(new Point(line.X2, line.Y2), true, false);
                        break;
                    case CircleSeg circle when IsRadiusValid(circle.R):
                        paths.Children.Add(new EllipseGeometry(new Point(circle.Cx, circle.Cy), circle.R, circle.R));
                        break;
                    case ArcSeg arc when IsRadiusValid(arc.R) && Math.Abs(arc.SweepRad) >= 2 * Math.PI - 1e-9:
                        paths.Children.Add(new EllipseGeometry(new Point(arc.Cx, arc.Cy), arc.R, arc.R));
                        break;
                    case ArcSeg arc when IsRadiusValid(arc.R):
                        drawing.BeginFigure(PointOnArc(arc, arc.StartRad), false, false);
                        drawing.ArcTo(PointOnArc(arc, arc.StartRad + arc.SweepRad), new Size(arc.R, arc.R),
                            0, Math.Abs(arc.SweepRad) > Math.PI,
                            arc.SweepRad >= 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
                        break;
                }
            }
        }
        paths.Children.Add(segments);
        paths.Freeze();
        return paths;
    }

    private static bool IsRadiusValid(double radius) => radius > 0 && double.IsFinite(radius);

    private static Point PointOnArc(ArcSeg arc, double angle) =>
        new(arc.Cx + arc.R * Math.Cos(angle), arc.Cy + arc.R * Math.Sin(angle));
}
