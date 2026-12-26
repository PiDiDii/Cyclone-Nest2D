using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal sealed class CamPathRow
{
    public CamPathRow(CamPath path, int sequence, CamPathEdit edit)
    {
        Path = path;
        Sequence = sequence;
        JointCount = edit.Joints?.Count ?? 0;
        LeadCount = CamStatistics.CountLeads(edit);
        Edited = edit.Reversed || edit.Start != 0 || JointCount > 0 || LeadCount > 0 || edit.OrderLocked || edit.StartLocked;
        KindKey = path.Kind switch { CamPathKind.Hole => "hole", CamPathKind.Mark => "mark", _ => "outer" };
        KindLabel = path.Kind switch { CamPathKind.Hole => "Lỗ", CamPathKind.Mark => "Khắc", _ => "Biên ngoài" };
        Meta = $"{path.Length:0.##} mm" + (JointCount > 0 ? $" · {JointCount} M-Joint" : "") +
            (LeadCount > 0 ? $" · {LeadCount} râu" : "");
        SearchText = $"{PartLabel} {KindLabel} {KindKey} {sequence} {Meta}";
    }

    public CamPath Path { get; }
    public int Sequence { get; }
    public bool Edited { get; }
    public int JointCount { get; }
    public int LeadCount { get; }
    public string KindKey { get; }
    public string KindLabel { get; }
    public string PartLabel => Path.PartLabel;
    public string Meta { get; }
    public string JointTag => $"J {JointCount}";
    public string LeadTag => $"R {LeadCount}";
    public string Tooltip => $"{Sequence} · {KindLabel} · {PartLabel} · {Meta}";
    internal string SearchText { get; }
}

public partial class CamPage
{
    private CamPathRow[] _rows = [];
    private string _pathFilter = "all";

    private void ShowPaths(CamEditor editor)
    {
        if (_rows.Length == 0)
        {
            _rows = editor.Paths.Select((path, index) => new CamPathRow(path, index + 1, editor.Edits[path.Id])).ToArray();
            FilterPaths();
        }
        UpdateSelectInfo(editor);
        Dispatcher.InvokeAsync(RevealSelection, DispatcherPriority.Loaded);
    }

    private void UpdateSelectInfo(CamEditor editor)
    {
        if (editor.Tool != CamTool.Select || editor.Selected is not { } path) return;
        var row = new CamPathRow(path, editor.Sequence, editor.Edits[path.Id]);
        SelectedName.Text = row.PartLabel;
        SelectedName.ToolTip = row.Tooltip;
        SelectedKind.Text = row.KindLabel;
        SelectedEdited.Visibility = row.Edited ? Visibility.Visible : Visibility.Collapsed;
        SelectedLength.Text = $"{path.Length:0.##} mm";
        SelectedSequence.Text = $"#{editor.Sequence} / {editor.Paths.Count}";
        SelectedJoints.Text = $"{row.JointCount} điểm";
        SelectedLeads.Text = $"{row.LeadCount} râu";
        SelectedNote.Text = editor.PickingStart
            ? "Bấm lên đường đang chọn để đặt điểm đầu mới. Nhấn Esc để hủy."
            : !path.IsClosed ? $"{editor.Direction} · Đảo chiều để đổi đầu mút của nét hở."
            : $"{editor.Direction} · Đổi điểm đầu hoặc chiều sẽ đổi hướng đi và vị trí nối râu.";
        PickText.Text = editor.PickingStart ? "Hủy đặt điểm đầu" : "Đặt điểm đầu";
    }

    private void FilterPaths()
    {
        var words = PathSearch.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var rows = _rows.Where(row => (_pathFilter == "all" || row.KindKey == _pathFilter) &&
            words.All(word => row.SearchText.Contains(word, StringComparison.OrdinalIgnoreCase))).ToArray();
        PathList.ItemsSource = rows;
        // Bộ lọc có thể tạm ẩn đường được chọn. Giữ lựa chọn trong CamEditor.
        PathList.GetBindingExpression(Selector.SelectedValueProperty)?.UpdateTarget();
        PathEmpty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        PathCountLabel.Text = rows.Length == _rows.Length ? $"{rows.Length} đường" : $"{rows.Length}/{_rows.Length} đường";
        RevealSelection();
    }

    private void PathSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_syncing && _rows.Length != 0) FilterPaths();
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string key }) return;
        _pathFilter = key;
        foreach (var chip in FilterBar.Children.OfType<ToggleButton>()) chip.IsChecked = chip == sender;
        FilterPaths();
    }

    private void PathList_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Dispatcher.InvokeAsync(RevealSelection, DispatcherPriority.ContextIdle);

    private void PathList_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        // Cuộn đến dòng trong danh sách không được đẩy thẻ thông tin khỏi bảng hẹp.
        if (!PathList.IsKeyboardFocusWithin && e.TargetObject is ScrollViewer) e.Handled = true;
    }

    private void RevealSelection()
    {
        if (PathList.IsVisible && PathList.SelectedItem is CamPathRow row)
            PathList.ScrollIntoView(row);
    }

    private void Paths_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PathList.SelectedItem != null) Drawing.FocusSelection();
    }
}
