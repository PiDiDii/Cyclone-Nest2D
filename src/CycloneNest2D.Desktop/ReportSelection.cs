using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CycloneNest2D.Desktop;

/// <summary>Preview-only hit regions. The printed and exported drawings never contain a selection.</summary>
internal sealed class ReportSelection
{
    private readonly List<(int Sheet, int Id, Geometry Shape)> _regions = [];

    public void Add(int sheet, int id, Geometry shape) => _regions.Add((sheet, id, shape));

    public void Attach(Canvas canvas, Action<int, int> notify)
    {
        const double scale = NestingReportPagePlan.DipPerPoint;
        var overlay = new Path
        {
            Fill = new SolidColorBrush(Color.FromArgb(108, 255, 197, 46)),
            Stroke = new SolidColorBrush(Color.FromRgb(21, 86, 181)),
            StrokeThickness = 1.15,
            RenderTransform = new ScaleTransform(scale, scale),
            IsHitTestVisible = false
        };
        canvas.Children.Add(overlay);
        (int, int) selected = (-1, 0);

        (int, int) Hit(MouseEventArgs e)
        {
            var p = e.GetPosition(canvas);
            var point = new Point(p.X / scale, p.Y / scale);
            for (int i = _regions.Count - 1; i >= 0; i--)
            {
                var region = _regions[i];
                if (region.Shape.Bounds.Contains(point) && region.Shape.FillContains(point))
                    return (region.Sheet, region.Id);
            }
            return (-1, 0);
        }

        canvas.MouseMove += (_, e) => canvas.Cursor = Hit(e).Item2 == 0 ? null : Cursors.Hand;
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            var hit = Hit(e);
            selected = selected == hit ? (-1, 0) : hit;
            var group = new GeometryGroup();
            foreach (var (sheet, id, shape) in _regions)
                if (selected == (sheet, id)) group.Children.Add(shape);
            overlay.Data = group;
            notify(selected.Item1, selected.Item2);
        };
    }
}
