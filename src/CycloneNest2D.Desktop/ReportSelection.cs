using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CycloneNest2D.Desktop;

/// <summary>Preview-only hit regions. The printed and exported drawings never contain a selection.</summary>
internal sealed class ReportSelection
{
    private readonly record struct Region(int Sheet, int Id, Geometry Shape, Rect Bounds,
        bool Highlight, Func<Point, bool>? Contains);

    private readonly List<Region> _regions = [];
    private readonly Path _overlay = new()
    {
        Fill = new SolidColorBrush(Color.FromArgb(108, 255, 197, 46)),
        Stroke = new SolidColorBrush(Color.FromRgb(21, 86, 181)),
        StrokeThickness = 1.15,
        RenderTransform = new ScaleTransform(NestingReportPagePlan.DipPerPoint, NestingReportPagePlan.DipPerPoint),
        IsHitTestVisible = false
    };
    private (int Sheet, int Id) _selected = (-1, 0);

    public void Add(int sheet, int id, Geometry shape, bool highlight = true, Func<Point, bool>? contains = null) =>
        _regions.Add(new Region(sheet, id, shape, shape.Bounds, highlight, contains));

    public void Highlight((int Sheet, int Id) selected)
    {
        if (_selected == selected) return;
        _selected = selected;
        if (selected.Id == 0)
        {
            _overlay.Data = null;
            return;
        }
        var group = new GeometryGroup();
        foreach (var region in _regions)
            if (region.Highlight && selected == (region.Sheet, region.Id)) group.Children.Add(region.Shape);
        _overlay.Data = group;
    }

    internal (int Sheet, int Id) Hit(Point point)
    {
        for (int i = _regions.Count - 1; i >= 0; i--)
        {
            var region = _regions[i];
            if (region.Bounds.Contains(point) &&
                (region.Contains?.Invoke(point) ?? region.Shape.FillContains(point)))
                return (region.Sheet, region.Id);
        }
        return (-1, 0);
    }

    public void Attach(Canvas canvas, Action<int, int> notify)
    {
        const double scale = NestingReportPagePlan.DipPerPoint;
        canvas.Children.Add(_overlay);

        (int Sheet, int Id) HitMouse(MouseEventArgs e)
        {
            var p = e.GetPosition(canvas);
            return Hit(new Point(p.X / scale, p.Y / scale));
        }

        canvas.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Released)
                canvas.Cursor = HitMouse(e).Id == 0 ? null : Cursors.Hand;
        };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            var hit = HitMouse(e);
            Highlight(_selected == hit ? (-1, 0) : hit);
            notify(_selected.Sheet, _selected.Id);
        };
    }
}
