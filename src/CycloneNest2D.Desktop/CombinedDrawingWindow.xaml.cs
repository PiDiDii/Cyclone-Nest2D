using System.Windows;
using System.Windows.Controls;
using CycloneNest2D.Core;

namespace CycloneNest2D.Desktop;

public partial class CombinedDrawingWindow : Window
{
    private readonly CombinedDrawing drawing;
    private int currentPoint;
    private int reviewCount;
    private bool reviewQueued;

    public CombinedDrawingWindow(CombinedDrawing drawing)
    {
        InitializeComponent();
        this.drawing = drawing;
        Rows.ItemsSource = drawing.Labels;
        ShapeIds.ItemsSource = drawing.Groups.Select(g => g.Id).ToArray();
        Map.Load(drawing);
        Rows.SourceUpdated += (_, _) => QueueReview();
        Rows.CellEditEnding += (_, _) => QueueReview();
        UpdateSummary();
        Hint.Text = "Chọn dòng để xem hình, sửa nhãn hoặc đổi hình. GBV_Label dùng Not Cut, IV_MARK_THROUGH dùng Attach.";
        if (drawing.Warnings.Count > 0) Hint.Text += " " + string.Join(" ", drawing.Warnings.Distinct().Take(3));
        Rows.SelectedItem = drawing.Labels.FirstOrDefault(l => l.HasBlockingIssue)
            ?? drawing.Labels.FirstOrDefault(l => l.HasWarning) ?? drawing.Labels.FirstOrDefault();
        Loaded += (_, _) => { if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem); };
    }

    private void UpdateSummary()
    {
        int warnings = drawing.Labels.Count(l => l.HasWarning);
        int issues = drawing.Labels.Count(l => l.HasBlockingIssue);
        int matched = drawing.Labels.Where(l => l.GroupId.HasValue).Select(l => l.GroupId).Distinct().Count();
        Summary.Text = $"{drawing.Labels.Count} nhãn · {matched}/{drawing.Groups.Count} hình đã ghép · {drawing.Labels.Count - issues} dòng có thể nhập · {warnings} cảnh báo · {issues} dòng cần sửa";
        reviewCount = drawing.Labels.Count(l => l.NeedsReview);
    }

    // The TextBox may leave the visual tree before its SourceUpdated bubbles to
    // the grid. Wait until the cell commits, including when the user presses Tab.
    private void QueueReview()
    {
        if (reviewQueued) return;
        reviewQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            reviewQueued = false;
            ReviewChanges();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ReviewChanges()
    {
        drawing.Revalidate();
        UpdateSummary();
        RefreshPart();
    }

    private void SelectRow(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource == Rows) RefreshPart();
    }

    private void SelectNextIssue(object sender, RoutedEventArgs e)
    {
        if (!Rows.CommitEdit(DataGridEditingUnit.Cell, true) || !Rows.CommitEdit(DataGridEditingUnit.Row, true)) return;
        for (int step = 1; step <= Rows.Items.Count; step++)
        {
            int index = (Rows.SelectedIndex + step) % Rows.Items.Count;
            if (Rows.Items[index] is not DrawingLabel { NeedsReview: true } label) continue;
            Rows.SelectedIndex = index;
            Rows.ScrollIntoView(label);
            return;
        }
    }

    private void RefreshPart()
    {
        var row = Rows.SelectedItem as DrawingLabel;
        Map.SelectPart(row);
        Caption.Text = row is { GroupId: not null } ? row.Name : "Chưa ghép hình";
        if (row is { SourceText.Length: > 0 }) Caption.Text += $" · Nhãn gốc {row.SourceText}";
        Caption.ToolTip = Caption.Text;
        NextIssue.Visibility = reviewCount > 1 || reviewCount == 1 && row?.NeedsReview != true
            ? Visibility.Visible : Visibility.Collapsed;
        IssuePanel.Visibility = row?.NeedsReview == true ? Visibility.Visible : Visibility.Collapsed;
        if (row?.NeedsReview != true) return;
        IssueText.Text = row.Note;
        currentPoint = 0;
        UpdateLocation();
    }

    private void UpdateLocation()
    {
        int count = Map.PointCount;
        FocusPoint.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextPoint.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (count == 0)
        {
            LocationText.Text = "Đối chiếu toàn bộ hình với bản vẽ gốc.";
            LocationText.ToolTip = null;
            return;
        }
        var source = Map.SourcePoint(currentPoint);
        var point = Map.LocalPoint(currentPoint);
        string prefix = count > 1 ? $"Vị trí {currentPoint + 1}/{count} · " : "";
        string origin = Rows.SelectedItem is DrawingLabel { GroupId: not null }
            ? "Từ góc dưới trái hình" : "Tọa độ bản vẽ";
        LocationText.Text = $"{prefix}{origin} · X {point.X:0.####} · Y {point.Y:0.####} mm";
        LocationText.ToolTip = $"Tọa độ bản vẽ · X {source.X:0.####} · Y {source.Y:0.####} mm";
    }

    private void FitPart(object sender, RoutedEventArgs e) => Map.Fit();

    private void FocusIssue(object sender, RoutedEventArgs e) => Map.FocusPoint(currentPoint);

    private void FocusNextIssue(object sender, RoutedEventArgs e)
    {
        if (Map.PointCount == 0) return;
        currentPoint = (currentPoint + 1) % Map.PointCount;
        UpdateLocation();
        Map.FocusPoint(currentPoint);
    }

    private void ShowOverview(object sender, RoutedEventArgs e)
    {
        var overview = Map.CreateOverview();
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
        ReviewChanges();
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
