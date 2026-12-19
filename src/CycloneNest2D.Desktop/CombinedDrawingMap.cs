using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CycloneNest2D.Core;
using PartGroup = CycloneNest2D.Core.DrawingGroup;

namespace CycloneNest2D.Desktop;

/// <summary>Vẽ biên dạng và dấu chẩn đoán độc lập với dữ liệu gia công.</summary>
public sealed class CombinedDrawingMap : FrameworkElement
{
    private CombinedDrawing? drawing;
    private DrawingLabel? label;
    private PartGroup? group;
    private Bbox bounds, area;
    private Point center;
    private double zoom = 1;
    private bool overview;
    private Dictionary<int, StreamGeometry> outlines = [];
    private static readonly Pen Ring = new(new SolidColorBrush(Color.FromRgb(234, 35, 48)), 2.8);

    static CombinedDrawingMap() => Ring.Freeze();

    public CombinedDrawingMap()
    {
        ClipToBounds = true;
        ToolTip = "Lăn chuột để phóng to tại con trỏ. Nhấp đúp để vừa khung.";
    }

    // A geometry point is local to its group in mm. A label anchor already
    // uses source coordinates, which may be in inches or far from the origin.
    private static Point SourcePoint(PartGroup part, int index, double unitScale)
    {
        var p = part.IssuePoints[index];
        return new Point(part.Bounds.MinX + p.X / unitScale, part.Bounds.MinY + p.Y / unitScale);
    }

    private static bool HasAnchor(DrawingLabel? row) => row is { HasSourceLabel: true, HasLabelIssue: true };
    public int PointCount => (group?.IssuePoints.Count ?? 0) + (HasAnchor(label) ? 1 : 0);

    private Point PointAt(int index) => group != null && index < group.IssuePoints.Count
        ? SourcePoint(group, index, drawing!.UnitScale)
        : new Point(label!.X, label.Y);

    public Point SourcePoint(int index)
    {
        var p = PointAt(index);
        return new Point(p.X * drawing!.UnitScale, p.Y * drawing.UnitScale);
    }

    public Point LocalPoint(int index)
    {
        if (group == null) return SourcePoint(index);
        if (index < group.IssuePoints.Count)
        {
            var p = group.IssuePoints[index];
            return new Point(p.X, p.Y);
        }
        return new Point((label!.X - group.Bounds.MinX) * drawing!.UnitScale,
                         (label.Y - group.Bounds.MinY) * drawing.UnitScale);
    }

    public void Load(CombinedDrawing value)
    {
        drawing = value;
        outlines = [];
        bounds = Bbox.Empty;
        foreach (var row in value.Labels)
            if (row.HasSourceLabel) bounds.Add(row.X, row.Y);
        foreach (var part in value.Groups) bounds.Add(part.Bounds);
        SelectPart(null);
    }

    public CombinedDrawingMap CreateOverview()
    {
        var view = new CombinedDrawingMap { overview = true, drawing = drawing, bounds = bounds, outlines = outlines };
        view.SelectPart(label);
        return view;
    }

    public void SelectPart(DrawingLabel? row)
    {
        var selected = row?.GroupId is int id && drawing != null && id > 0 && id <= drawing.Groups.Count
            ? drawing.Groups[id - 1] : null;
        var next = overview || selected == null ? bounds : selected.Bounds;
        if (row is { HasSourceLabel: true, HasLabelIssue: true }) next.Add(row.X, row.Y);
        bool reset = row != label || selected != group || !area.Equals(next);
        (label, group, area) = (row, selected, next);
        if (reset) Fit();
        else InvalidateVisual();
    }

    public void Fit()
    {
        zoom = 1;
        center = new Point(area.MinX + area.Width / 2, area.MinY + area.Height / 2);
        InvalidateVisual();
    }

    private double FitScale => Math.Min((ActualWidth - 54) / Math.Max(1e-8, area.Width),
                                         (ActualHeight - 54) / Math.Max(1e-8, area.Height));

    public void FocusPoint(int index)
    {
        if (drawing == null || index < 0 || index >= PointCount || FitScale <= 0) return;
        center = PointAt(index);
        zoom = Math.Clamp(14 * drawing.UnitScale / FitScale, 2, 256);
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (area.IsEmpty || FitScale <= 0) return;
        var point = e.GetPosition(this);
        double next = Math.Clamp(zoom * (e.Delta > 0 ? 1.5 : 1 / 1.5), 1, 256);
        if (next == 1) Fit();
        else
        {
            double delta = (1 / zoom - 1 / next) / FitScale;
            center.Offset((point.X - ActualWidth / 2) * delta, (ActualHeight / 2 - point.Y) * delta);
            zoom = next;
            InvalidateVisual();
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Fit();
    }

    // Build only what is visible. The overview shares these frozen paths.
    private StreamGeometry Outline(PartGroup part)
    {
        if (outlines.TryGetValue(part.Id, out var path)) return path;
        path = new StreamGeometry();
        using (var ctx = path.Open())
        {
            foreach (var seg in part.Segments)
            {
                if (seg is LineSeg l)
                {
                    ctx.BeginFigure(new Point(l.X1, -l.Y1), false, false);
                    ctx.LineTo(new Point(l.X2, -l.Y2), true, false);
                }
                else if (seg is CircleSeg c)
                {
                    ctx.BeginFigure(new Point(c.Cx + c.R, -c.Cy), false, false);
                    ctx.ArcTo(new Point(c.Cx - c.R, -c.Cy), new Size(c.R, c.R), 0, false, SweepDirection.Clockwise, true, false);
                    ctx.ArcTo(new Point(c.Cx + c.R, -c.Cy), new Size(c.R, c.R), 0, false, SweepDirection.Clockwise, true, false);
                }
                else if (seg is ArcSeg a)
                {
                    Point At(double angle) => new(a.Cx + a.R * Math.Cos(angle), -a.Cy - a.R * Math.Sin(angle));
                    ctx.BeginFigure(At(a.StartRad), false, false);
                    ctx.ArcTo(At(a.StartRad + a.SweepRad), new Size(a.R, a.R), 0, Math.Abs(a.SweepRad) > Math.PI,
                        a.SweepRad > 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, false);
                }
            }
        }
        path.Freeze();
        outlines[part.Id] = path;
        return path;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var background = ThemePalette.Brush("ThumbBgBrush", Colors.WhiteSmoke);
        dc.DrawRectangle(background, null, new System.Windows.Rect(RenderSize));
        if (drawing == null || area.IsEmpty || FitScale <= 0 || !overview && label == null) return;
        bool all = overview || group == null;
        double k = FitScale * zoom, mm = k / drawing.UnitScale;
        double X(double x) => ActualWidth / 2 + (x - center.X) * k;
        double Y(double y) => ActualHeight / 2 - (y - center.Y) * k;
        var accent = ThemePalette.Brush("PrimaryDarkBrush", Colors.RoyalBlue);
        var secondary = ThemePalette.Brush("TextSecondaryBrush", Colors.SlateGray);
        var selectedPen = new Pen(accent, 2 / mm);
        var regularPen = new Pen(secondary, 0.9 / mm);
        var halo = new Pen(background, 5.4);
        void Mark(Point source, double radius)
        {
            var p = new Point(X(source.X), Y(source.Y));
            dc.DrawEllipse(null, halo, p, radius, radius);
            dc.DrawEllipse(null, Ring, p, radius, radius);
        }
        void MarkArea(PartGroup part)
        {
            var b = part.Bounds;
            var p = new Point(X(b.MinX + b.Width / 2), Y(b.MinY + b.Height / 2));
            double rx = 10 + b.Width * k / 2, ry = 10 + b.Height * k / 2;
            dc.DrawEllipse(null, Ring, p, rx, ry);
        }
        void DrawPart(PartGroup part)
        {
            var b = part.Bounds;
            if (X(b.MaxX) < -24 || X(b.MinX) > ActualWidth + 24 ||
                Y(b.MinY) < -24 || Y(b.MaxY) > ActualHeight + 24) return;
            dc.PushTransform(new MatrixTransform(mm, 0, 0, mm, X(b.MinX), Y(b.MinY)));
            dc.DrawGeometry(null, part == group ? selectedPen : regularPen, Outline(part));
            dc.Pop();
            if (all && (zoom >= 2 || drawing.Groups.Count <= 12))
            {
                var id = new FormattedText(part.Id.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, ThemePalette.AppTypeface, 11, secondary, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(id, new Point(X(b.MinX), Y(b.MaxY) - id.Height));
            }
            for (int i = 0; i < part.IssuePoints.Count; i++)
                Mark(SourcePoint(part, i, drawing.UnitScale), all ? 10 : Math.Clamp(2.5 * mm, 15, 40));
            if (part.ContourIssue != null && part.IssuePoints.Count == 0) MarkArea(part);
        }
        if (all)
        {
            foreach (var part in drawing.Groups) DrawPart(part);
            foreach (var row in drawing.Labels)
            {
                if (row != label && HasAnchor(row)) Mark(new Point(row.X, row.Y), 9);
                else if (!row.HasSourceLabel && row.HasLabelIssue &&
                         row.GroupId is int id && id > 0 && id <= drawing.Groups.Count)
                    MarkArea(drawing.Groups[id - 1]);
            }
        }
        else
        {
            DrawPart(group!);
            if (label is { HasLabelIssue: true, HasSourceLabel: false }) MarkArea(group!);
        }
        if (label is not { HasSourceLabel: true } || !all && !HasAnchor(label)) return;
        var point = new Point(X(label.X), Y(label.Y));
        if (HasAnchor(label)) Mark(new Point(label.X, label.Y), 15);
        dc.DrawEllipse(accent, null, point, 3, 3);
        if (!all || point.X < 0 || point.X > ActualWidth || point.Y < 0 || point.Y > ActualHeight) return;
        var title = new FormattedText(label.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            ThemePalette.AppTypeface, 12, accent, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        point.X = Math.Clamp(point.X - title.Width / 2, 0, Math.Max(0, ActualWidth - title.Width));
        point.Y += point.Y < title.Height + 19 ? 19 : -title.Height - 19;
        dc.DrawRectangle(background, null, new System.Windows.Rect(point, new Size(title.Width, title.Height)));
        dc.DrawText(title, point);
    }
}
