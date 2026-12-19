using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CycloneNest2D.Core;

namespace CycloneNest2D.Desktop;

public partial class CombinedDrawingWindow : Window
{
    private readonly CombinedDrawing drawing;

    public CombinedDrawingWindow(CombinedDrawing drawing)
    {
        InitializeComponent();
        this.drawing = drawing;
        Rows.ItemsSource = drawing.Labels;
        ShapeIds.ItemsSource = drawing.Groups.Select(g => g.Id).ToArray();
        Map.Load(drawing);
        Rows.SourceUpdated += (_, _) => RefreshPart();
        Rows.CurrentCellChanged += (_, _) => RefreshPart();
        Rows.SelectedIndex = 0;
        int ready = drawing.Labels.Count(l => l.Include);
        int warnings = drawing.Labels.Count(l => l.HasWarning);
        int issues = drawing.Labels.Count(l => l.HasBlockingIssue);
        int matched = drawing.Labels.Where(l => l.GroupId.HasValue).Select(l => l.GroupId).Distinct().Count();
        Summary.Text = $"{drawing.Labels.Count} nhãn · {matched}/{drawing.Groups.Count} hình đã ghép · {ready} dòng có thể nhập · {warnings} cảnh báo · {issues} dòng cần sửa";
        Hint.Text = "Chọn dòng để xem hình. Có thể đổi số hình, sửa nhãn hoặc bỏ chọn. GBV_Label: Not Cut · IV_MARK_THROUGH: Attach.";
        if (drawing.Warnings.Count > 0) Hint.Text += " " + string.Join(" ", drawing.Warnings.Distinct().Take(3));
    }

    private void SelectRow(object sender, SelectionChangedEventArgs e)
        => RefreshPart();

    private void RefreshPart()
    {
        Map.Selected = Rows.SelectedItem as DrawingLabel;
        Caption.Text = Map.Selected is { GroupId: not null } row ? row.Name : "Chưa ghép hình";
        if (Map.Selected is { SourceText.Length: > 0 } label)
            Caption.Text += $" · Nhãn gốc: {label.SourceText}";
        Map.Fit();
    }

    private void ShowOverview(object sender, RoutedEventArgs e)
    {
        var overview = new CombinedDrawingMap { Overview = true, Selected = Map.Selected, ClipToBounds = true };
        overview.Load(drawing);
        var window = new Window
        {
            Title = "Toàn cảnh bản vẽ DXF/DWG", Content = overview, Width = 1050, Height = 650,
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowState = WindowState.Maximized, ResizeMode = ResizeMode.CanResize
        };
        window.ShowDialog();
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (!Rows.CommitEdit(DataGridEditingUnit.Cell, true) || !Rows.CommitEdit(DataGridEditingUnit.Row, true)) return;
        var selected = drawing.Labels.Where(l => l.Include).ToArray();
        if (selected.Length == 0 || selected.Any(l => l.GroupId == null || !l.Parse(out _, out _)))
        {
            Hint.Text = "Mỗi dòng nhập cần có hình, tên, số lượng nguyên dương, độ dày dương và vật liệu.";
            return;
        }
        if (selected.Select(l => l.GroupId).Distinct().Count() != selected.Length)
        {
            Hint.Text = "Có hai nhãn đang chọn cùng một hình. Hãy sửa cột Hình.";
            return;
        }
        if (selected.Select(l => l.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selected.Length)
        {
            Hint.Text = "Có mã chi tiết trùng nhau. Hãy kiểm tra tên và số lượng trước khi nhập.";
            return;
        }
        var ids = selected.Select(l => l.GroupId).ToHashSet();
        var omitted = drawing.Groups.Where(g => !ids.Contains(g.Id)).Select(g => g.Id).ToArray();
        long quantity = selected.Sum(l => { l.Parse(out _, out int n); return (long)n; });
        string message = $"Nhập {selected.Length}/{drawing.Labels.Count} dòng nhãn, tổng số lượng {quantity}.";
        if (omitted.Length > 0)
            message += $"\n{omitted.Length} hình sẽ bị bỏ qua (số hình: {string.Join(", ", omitted.Take(20))}{(omitted.Length > 20 ? "…" : "")}).";
        int flagged = selected.Count(l => l.NeedsReview || drawing.Groups[l.GroupId!.Value - 1].ContourIssue != null);
        if (flagged > 0) message += $"\nCó {flagged} dòng đã chọn cần đối chiếu với bản vẽ gốc.";
        if (drawing.Warnings.Count > 0) message += "\nCảnh báo khi đọc DXF/DWG: " + string.Join("\n", drawing.Warnings.Distinct());
        const string title = "Đối chiếu trước khi nhập";
        const string confirmText = "Xác nhận nhập";
        bool accepted = omitted.Length > 0 || flagged > 0 || drawing.Warnings.Count > 0
            ? ConfirmationDialog.ConfirmWarning(this, title, message, confirmText)
            : ConfirmationDialog.Confirm(this, title, message, confirmText);
        if (!accepted) return;
        DialogResult = true;
    }
}

public sealed class CombinedDrawingMap : FrameworkElement
{
    private CombinedDrawing? drawing;
    private Bbox bounds;
    private Point origin;
    private double zoom = 1;
    private readonly Dictionary<int, StreamGeometry> outlines = [];
    public DrawingLabel? Selected { get; set; }
    public bool Overview { get; init; }

    public CombinedDrawingMap() => ToolTip = "Lăn chuột để phóng to tại con trỏ. Nhấp đúp để vừa khung.";

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var point = e.GetPosition(this);
        double next = Math.Clamp(zoom * (e.Delta > 0 ? 1.5 : 1 / 1.5), 1, 60);
        origin = next == 1 ? new Point() : point + (origin - point) * (next / zoom);
        zoom = next;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        Fit();
    }

    public void Fit()
    {
        origin = new Point();
        zoom = 1;
        InvalidateVisual();
    }

    public void Load(CombinedDrawing value)
    {
        drawing = value;
        bounds = Bbox.Empty;
        foreach (var label in value.Labels) bounds.Add(label.X, label.Y);
        foreach (var g in value.Groups)
        {
            bounds.Add(g.Bounds);
            var path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                foreach (var seg in g.Segments)
                {
                    if (seg is LineSeg l)
                    {
                        ctx.BeginFigure(new Point(l.X1, -l.Y1), false, false);
                        ctx.LineTo(new Point(l.X2, -l.Y2), true, false);
                    }
                    else if (seg is CircleSeg c)
                    {
                        ctx.BeginFigure(new Point(c.Cx + c.R, -c.Cy), false, false);
                        ctx.ArcTo(new Point(c.Cx - c.R, -c.Cy), new Size(c.R,c.R), 0, false, SweepDirection.Clockwise, true, false);
                        ctx.ArcTo(new Point(c.Cx + c.R, -c.Cy), new Size(c.R,c.R), 0, false, SweepDirection.Clockwise, true, false);
                    }
                    else if (seg is ArcSeg a)
                    {
                        Point At(double angle) => new(a.Cx + a.R * Math.Cos(angle), -a.Cy - a.R * Math.Sin(angle));
                        ctx.BeginFigure(At(a.StartRad), false, false);
                        ctx.ArcTo(At(a.StartRad + a.SweepRad), new Size(a.R,a.R), 0, Math.Abs(a.SweepRad) > Math.PI,
                            a.SweepRad > 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true, false);
                    }
                }
            }
            path.Freeze();
            outlines[g.Id] = path;
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var background = ThemePalette.Brush("ThumbBgBrush", Colors.WhiteSmoke);
        var accent = ThemePalette.Brush("PrimaryDarkBrush", Colors.RoyalBlue);
        var secondary = ThemePalette.Brush("TextSecondaryBrush", Colors.SlateGray);
        dc.DrawRectangle(background, null, new System.Windows.Rect(RenderSize));
        if (drawing == null || bounds.IsEmpty || ActualWidth < 25 || ActualHeight < 50) return;
        var selected = drawing.Groups.FirstOrDefault(g => g.Id == Selected?.GroupId);
        if (!Overview && selected == null) return;
        var area = Overview ? bounds : selected!.Bounds;
        double k = Math.Min((ActualWidth - 24) / Math.Max(1,area.Width), (ActualHeight - 48) / Math.Max(1,area.Height));
        double left = (ActualWidth - area.Width * k) / 2, top = (ActualHeight - area.Height * k) / 2;
        k *= zoom;
        double X(double x) => origin.X + left * zoom + (x - area.MinX) * k;
        double Y(double y) => origin.Y + top * zoom + (area.MaxY - y) * k;
        foreach (var g in drawing.Groups)
        {
            if (!Overview && g != selected) continue;
            // Segments use local millimetres, drawing bounds use the source units.
            double m = k / drawing.UnitScale;
            dc.PushTransform(new MatrixTransform(m,0,0,m,X(g.Bounds.MinX),Y(g.Bounds.MinY)));
            dc.DrawGeometry(null, new Pen(Selected?.GroupId == g.Id ? accent : secondary,
                (Selected?.GroupId == g.Id ? 2 : 0.8) / m), outlines[g.Id]);
            dc.Pop();
            if (Overview && (zoom >= 2 || drawing.Groups.Count <= 12))
            {
                var id = new FormattedText(g.Id.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, secondary, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(id, new Point(X(g.Bounds.MinX), Y(g.Bounds.MaxY) - id.Height));
            }
        }
        if (Overview && Selected is { } label)
        {
            var point = new Point(X(label.X), Y(label.Y));
            dc.DrawEllipse(accent, null, point, 3, 3);
            var title = new FormattedText(label.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 12, accent, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            point.X = Math.Max(0, Math.Min(point.X, ActualWidth - title.Width));
            dc.DrawRectangle(background, null, new System.Windows.Rect(point, new Size(title.Width, title.Height)));
            dc.DrawText(title, point);
        }
    }
}
