using System.Windows;
using System.Windows.Media;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

/// <summary>Compact view of the proposed contour order. The full route remains in Mô phỏng.</summary>
public sealed class CamOrderPreview : FrameworkElement
{
    private CamOptimizationResult? _plan;
    private double _left, _right, _bottom, _top;
    private int _step;
    public void SetPlan(CamOptimizationResult? plan)
    {
        _plan = plan;
        _step = plan?.Paths.Count ?? 0;
        if (plan is { Paths.Count: > 0 })
        {
            _left = _bottom = double.PositiveInfinity;
            _right = _top = double.NegativeInfinity;
            foreach (var p in plan.Paths.Take(250).SelectMany(path => path.Points))
            {
                _left = Math.Min(_left, p.X); _right = Math.Max(_right, p.X);
                _bottom = Math.Min(_bottom, p.Y); _top = Math.Max(_top, p.Y);
            }
        }
        InvalidateVisual();
    }
    public void SetStep(int step)
    {
        _step = Math.Clamp(step, 0, _plan?.Paths.Count ?? 0);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var background = TryFindResource("CardBgAltBrush") as Brush ?? Brushes.WhiteSmoke;
        dc.DrawRoundedRectangle(background, null, new Rect(0, 0, ActualWidth, ActualHeight), 6, 6);
        if (_plan is not { Paths.Count: > 0 } plan || ActualWidth < 25 || ActualHeight < 25) return;
        double width = Math.Max(1e-6, _right - _left), height = Math.Max(1e-6, _top - _bottom);
        double scale = Math.Min((ActualWidth - 16) / width, (ActualHeight - 16) / height);
        double x = (ActualWidth - width * scale) / 2, y = (ActualHeight - height * scale) / 2;
        Point Map((double X, double Y) p) => new(x + (p.X - _left) * scale, y + (_top - p.Y) * scale);
        var blue = new SolidColorBrush(Color.FromRgb(47, 101, 205));
        var muted = new SolidColorBrush(Color.FromRgb(140, 156, 178));
        var fill = new SolidColorBrush(Color.FromArgb(32, 47, 101, 205));
        var route = new Pen(blue, 1) { DashStyle = DashStyles.Dash };
        var outline = new Pen(blue, 1);
        var future = new Pen(muted, 1);
        Point? last = null;
        int count = Math.Min(250, plan.Paths.Count);
        for (int i = 0; i < count; i++)
        {
            var path = plan.Paths[i]; var edit = plan.Edits[path.Id];
            var start = Map(CamGeometry.PointAt(path, edit.Start));
            if (i < _step && last is { } from) dc.DrawLine(route, from, start);
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(Map(path.Points[0]), path.IsClosed && i < _step, path.IsClosed);
                int stride = Math.Max(1, path.Points.Count / 100);
                for (int j = stride; j < path.Points.Count; j += stride) ctx.LineTo(Map(path.Points[j]), true, false);
                if (!path.IsClosed) ctx.LineTo(Map(path.Points[^1]), true, false);
            }
            dc.DrawGeometry(i < _step && path.IsClosed ? fill : null, i < _step ? outline : future, geometry);
            if (i < _step)
            {
                dc.DrawEllipse(blue, null, start, 2, 2);
                last = path.IsClosed ? start : Map(path.Points[edit.Reversed ? 0 : path.Points.Count - 1]);
                if (count <= 45)
                {
                    var text = new FormattedText((i + 1).ToString(), System.Globalization.CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, blue, 1);
                    dc.DrawText(text, new Point(start.X + 3, start.Y - 12));
                }
            }
        }
    }
}
