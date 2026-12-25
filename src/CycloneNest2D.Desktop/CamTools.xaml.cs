using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamTools : UserControl
{
    internal Func<string?>? TechnologyKeyProvider { get; set; }
    internal Func<MainViewModel?>? OrderModelProvider { get; set; }
    private CamEditor? _editor;
    private bool _syncing;
    private CamPath? _path;
    private CancellationTokenSource? _optimization;
    private sealed record EdgeRow(CamEdge Edge, string Label);
    private CamScope Range => (CamScope)Math.Max(0, Scope.SelectedIndex);

    public CamTools()
    {
        InitializeComponent();
        OrderSelector.ModelProvider = () => OrderModelProvider?.Invoke();
        _timer.Tick += Advance;
        Unloaded += (_, _) => { Stop(); _optimization?.Cancel(); };
        DataContextChanged += (_, e) =>
        {
            Stop();
            _optimization?.Cancel();
            if (_editor != null) _editor.PropertyChanged -= Changed;
            _editor = e.NewValue as CamEditor;
            _path = null;
            EdgeList.ItemsSource = null;
            if (_editor == null) return;
            _editor.PropertyChanged += Changed;
            Scope.SelectedIndex = 0;
            _editor.JointWidth = Number(JointWidth);
            RefreshPanel();
        };
    }

    private static Visibility Show(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (_editor == null || _syncing) return;
        switch (e.PropertyName)
        {
            case nameof(CamEditor.Tool):
                Scope.SelectedIndex = 0;
                RefreshPanel();
                break;
            case nameof(CamEditor.Revision):
                RefreshPanel();
                break;
            case nameof(CamEditor.Selected) when _editor.Selected != _path:
                RefreshPanel();
                break;
            case nameof(CamEditor.SelectedJoint) when _editor.Tool == CamTool.Joints:
                UpdateJoint(_editor);
                break;
            case nameof(CamEditor.SelectedEdge) when _editor.Tool == CamTool.Edges:
                UpdateSelectedEdge(_editor);
                break;
        }
    }

    private void RefreshPanel()
    {
        if (_editor is not { Selected: { } path } editor) return;
        Stop();
        _syncing = true;
        try
        {
            _path = path;
            var tool = editor.Tool;
            bool technology = tool is CamTool.Joints or CamTool.Leads;
            bool cut = path.IsClosed && path.Kind != CamPathKind.Mark;
            Title.Text = tool switch
            {
                CamTool.Joints => "M-Joint · Điểm giữ phôi",
                CamTool.Leads => "Râu cắt",
                CamTool.Edges => "Cắt chung cạnh",
                CamTool.Order => "Thứ tự cắt",
                CamTool.Simulation => "Mô phỏng",
                _ => ""
            };
            JointPanel.Visibility = Show(tool == CamTool.Joints && cut);
            LeadPanel.Visibility = Show(tool == CamTool.Leads && cut);
            ScopePanel.Visibility = Show(technology || tool == CamTool.Order && ManualOrder.IsExpanded);
            Scope.Visibility = Show(!technology || cut);
            ProfilePanel.Visibility = Show(technology && cut);
            ProfileLabel.Text = $"{editor.Material} · {editor.Thickness:0.###} mm · {(path.Kind == CamPathKind.Hole ? "Lỗ" : "Biên ngoài")}";
            ProfileStatus.Text = "";
            EdgePanel.Visibility = Show(tool == CamTool.Edges);
            OrderPanel.Visibility = Show(tool == CamTool.Order);
            PlayPanel.Visibility = Show(tool == CamTool.Simulation);
            if (technology || tool == CamTool.Order) UpdateScope();
            switch (tool)
            {
                case CamTool.Joints: UpdateJoint(editor); break;
                case CamTool.Leads:
                    var edit = editor.Edits[path.Id];
                    DisplayLeads(edit.LeadIn, edit.LeadOut);
                    break;
                case CamTool.Edges:
                    UpdateEdges(editor);
                    break;
                case CamTool.Order:
                    NewSequence.Text = editor.Sequence.ToString();
                    OrderLength.Text = $"Chạy không {editor.Simulation.TravelLength:0.##} mm. Tối ưu sẽ hiển thị so sánh trước khi áp dụng.";
                    break;
                case CamTool.Simulation:
                    SetupPlayback(editor);
                    break;
            }
        }
        finally { _syncing = false; }
    }

    private void ManualOrder_Changed(object sender, RoutedEventArgs e)
    {
        if (ScopePanel != null && _editor?.Tool == CamTool.Order)
            ScopePanel.Visibility = Show(ManualOrder.IsExpanded);
    }

    private void ScopeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && _editor != null) UpdateScope();
    }

    private void UpdateScope()
    {
        if (_editor is not { Selected: { } path } editor) return;
        string kind = path.Kind switch { CamPathKind.Hole => "lỗ", CamPathKind.Mark => "nét khắc", _ => "biên ngoài" };
        ScopeLabel.Text = editor.Tool != CamTool.Order && (path.Kind == CamPathKind.Mark || !path.IsClosed)
            ? "Chọn lỗ hoặc biên ngoài để chỉnh công nghệ."
            : $"{(editor.Tool == CamTool.Order ? "Đảo chiều" : "Áp dụng cho")} {editor.Targets(Range).Count} {kind}.";
    }

    private static double Number(TextBox box) =>
        double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) &&
        double.IsFinite(n) ? n : double.NaN;
    private static string Format(double n) => n.ToString("G15", CultureInfo.CurrentCulture);
    private static int Integer(TextBox box) => int.TryParse(box.Text, out int value) ? value : 0;

    private void WidthChanged(object sender, TextChangedEventArgs e)
    {
        if (_editor != null) _editor.JointWidth = Number(JointWidth);
    }

    private void UpdateJoint(CamEditor editor)
    {
        int i = editor.SelectedJoint;
        bool active = i >= 0 && i < editor.Joints.Count;
        JointActions.Visibility = Show(active);
        JointInfo.Text = active
            ? $"Điểm {i + 1}/{editor.Joints.Count} · Cách đầu biên gốc {editor.Joints[i].Fraction * editor.Selected!.Length:0.##} mm"
            : $"Đường đang chọn có {editor.Joints.Count} điểm giữ phôi.";
        if (active) JointWidth.Text = Format(editor.Joints[i].Width);
    }

    private void Distribute_Click(object sender, RoutedEventArgs e) =>
        _editor?.AutoJoints(Range, Integer(JointAmount), Number(JointWidth), Distribution.SelectedIndex == 1 ? Number(JointAmount) : null);
    private void ClearJoints_Click(object sender, RoutedEventArgs e) => _editor?.ClearJoints(Range);
    private void Resize_Click(object sender, RoutedEventArgs e) => _editor?.ResizeJoint(_editor.SelectedJoint, Number(JointWidth));
    private void Remove_Click(object sender, RoutedEventArgs e) => _editor?.RemoveJoint(_editor.SelectedJoint);

    private void LeadTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExitAngleLabel == null) return;
        EntrySizeLabel.Text = EntryType.SelectedIndex == 1 ? "Bán kính (mm)" : "Chiều dài (mm)";
        ExitSizeLabel.Text = ExitType.SelectedIndex == 1 ? "Bán kính (mm)" : "Chiều dài (mm)";
        EntryAngleLabel.Text = EntryType.SelectedIndex == 1 ? "Góc quét (°)" : "Góc tiếp tuyến (°)";
        ExitAngleLabel.Text = ExitType.SelectedIndex == 1 ? "Góc quét (°)" : "Góc tiếp tuyến (°)";
    }

    private void DisplayLeads(CamLead? incoming, CamLead? outgoing)
    {
        EntryOn.IsChecked = incoming != null;
        ExitOn.IsChecked = outgoing != null;
        if (incoming != null)
        {
            EntryType.SelectedIndex = (int)incoming.Kind;
            EntrySize.Text = Format(incoming.Kind == CamLeadKind.Arc ? incoming.Radius : incoming.Length);
            EntryAngle.Text = Format(incoming.Angle);
        }
        if (outgoing != null)
        {
            ExitType.SelectedIndex = (int)outgoing.Kind;
            ExitSize.Text = Format(outgoing.Kind == CamLeadKind.Arc ? outgoing.Radius : outgoing.Length);
            ExitAngle.Text = Format(outgoing.Angle);
        }
    }

    private static CamLead? ReadLead(CheckBox enabled, ComboBox type, TextBox size, TextBox angle)
    {
        if (enabled.IsChecked != true) return null;
        var value = Number(size);
        var degrees = Number(angle);
        if (!(value > 1e-7) || degrees is not (> 0 and <= 180))
            throw new InvalidDataException("Nhập kích thước râu dương và góc lớn hơn 0° đến 180°.");
        return type.SelectedIndex == 1 ? new(CamLeadKind.Arc, 0, degrees, value) : new(CamLeadKind.Straight, value, degrees, 0);
    }

    private void ApplyLeads_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null) return;
        try
        {
            var entry = ReadLead(EntryOn, EntryType, EntrySize, EntryAngle);
            var exit = ReadLead(ExitOn, ExitType, ExitSize, ExitAngle);
            if (entry == null && exit == null) { _editor.Error = "Hãy bật râu vào hoặc râu ra."; return; }
            _editor.ApplyLeads(Range, entry, exit, AutoStart.IsChecked == true);
        }
        catch (InvalidDataException ex) { _editor.Error = ex.Message; }
    }
    private void ClearLeads_Click(object sender, RoutedEventArgs e)
    {
        _editor?.ApplyLeads(Range, null, null);
        DisplayLeads(null, null);
    }

    private void UpdateEdges(CamEditor editor)
    {
        Kerf.Text = Format(editor.Kerf);
        var paths = editor.Paths.ToDictionary(p => p.Id);
        var merged = editor.EnabledEdges.Select(e => e.Id).ToHashSet();
        EdgeInfo.Text = editor.Edges.Count == 0
            ? "Không có cạnh thẳng trùng nhau. Kiểm tra khe hở và vị trí hai chi tiết trong Nesting."
            : $"Đã ghép {merged.Count}/{editor.Edges.Count} cạnh · Giảm {editor.EnabledEdges.Sum(e => e.Length):0.##} mm cắt";
        EdgeList.ItemsSource = editor.Edges.Select((edge, i) => new EdgeRow(edge,
            $"{(merged.Contains(edge.Id) ? "✓ " : "")}{i + 1} · {paths[edge.FirstId].PartLabel} / {paths[edge.SecondId].PartLabel}")).ToArray();
        EdgeList.Visibility = AllEdges.Visibility = ToggleEdge.Visibility = Show(editor.Edges.Count > 0);
        UpdateSelectedEdge(editor);
    }

    private void UpdateSelectedEdge(CamEditor editor)
    {
        if (editor.SelectedEdge is not { } edge) { EdgeDetail.Text = ""; return; }
        EdgeList.SelectedItem = EdgeList.Items.OfType<EdgeRow>().FirstOrDefault(row => row.Edge == edge);
        ToggleEdge.Content = editor.EnabledEdges.Contains(edge) ? "Hủy ghép cạnh này" : "Ghép cạnh này";
        EdgeDetail.Text = $"{edge.Length:0.###} mm · ({edge.Start.X:0.##}, {edge.Start.Y:0.##}) → ({edge.End.X:0.##}, {edge.End.Y:0.##})";
    }
    private void EdgeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && _editor != null && EdgeList.SelectedItem is EdgeRow row) _editor.SelectedEdge = row.Edge;
    }
    private void ToggleEdge_Click(object sender, RoutedEventArgs e) => _editor?.ToggleEdge(Number(Kerf));
    private void Merge_Click(object sender, RoutedEventArgs e) => _editor?.SetAllEdges(true, Number(Kerf));
    private void Unmerge_Click(object sender, RoutedEventArgs e) => _editor?.SetAllEdges(false, Number(Kerf));
    private void Kerf_Click(object sender, RoutedEventArgs e) => _editor?.SetKerf(Number(Kerf));

    private void MoveTo_Click(object sender, RoutedEventArgs e) => _editor?.MoveTo(Integer(NewSequence));
    private void ReverseGroup_Click(object sender, RoutedEventArgs e) => _editor?.Reverse(Range);
    private void LockOrder_Click(object sender, RoutedEventArgs e) =>
        _editor?.LockSelectedOrder(((CheckBox)sender).IsChecked == true);
    private void LockStart_Click(object sender, RoutedEventArgs e) =>
        _editor?.LockSelectedStart(((CheckBox)sender).IsChecked == true);
    private async void QuickOptimize_Click(object sender, RoutedEventArgs e) => await Optimize(CamOptimizationMode.Quick);
    private async void AdvancedOptimize_Click(object sender, RoutedEventArgs e) => await Optimize(CamOptimizationMode.Advanced);
    private async void AnnealOptimize_Click(object sender, RoutedEventArgs e) => await Optimize(CamOptimizationMode.Annealing);
    private void CancelOptimize_Click(object sender, RoutedEventArgs e) => _optimization?.Cancel();

    private async Task Optimize(CamOptimizationMode mode)
    {
        if (_editor is not { } editor || _optimization != null) return;
        var owner = Window.GetWindow(this);
        if (owner == null) return;
        var request = editor.PrepareOptimization();
        using var cancel = new CancellationTokenSource();
        _optimization = cancel;
        QuickOptimize.IsEnabled = AdvancedOptimize.IsEnabled = AnnealOptimize.IsEnabled = LearningButton.IsEnabled = false;
        CancelOptimize.Visibility = Visibility.Visible;
        OrderLength.Text = "Đang tìm phương án…";
        try
        {
            var result = await Task.Run(() => CamOptimizer.Run(request, mode, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || !IsLoaded || !ReferenceEquals(_editor, editor)) return;
            double saved = result.Before.Travel - result.After.Travel;
            string percent = result.Before.Travel > 1e-7 ? $" ({100 * saved / result.Before.Travel:0.#}%)" : "";
            string summary = $"Chạy không: {result.Before.Travel:0.##} → {result.After.Travel:0.##} mm\n" +
                (saved >= 0 ? $"Giảm {saved:0.##} mm{percent}\n" : $"Tăng {-saved:0.##} mm\n") +
                $"Chiều dài cắt: {result.Before.Cutting:0.##} → {result.After.Cutting:0.##} mm\n" +
                $"Lượt đục dự kiến: {result.Before.Pierces} → {result.After.Pierces}\n\n{result.Message}";
            if (result.Changed)
            {
                if (ConfirmationDialog.Confirm(owner, "So sánh đường gia công", summary, "Áp dụng") &&
                    !editor.ApplyOptimization(result))
                    ConfirmationDialog.Inform(owner, "Chưa áp dụng", editor.Error ?? "Hãy tối ưu lại.");
            }
            else ConfirmationDialog.Inform(owner, "So sánh đường gia công", summary);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            if (IsLoaded) ConfirmationDialog.Error(owner, "Không thể tối ưu", ex.Message);
        }
        finally
        {
            _optimization = null;
            QuickOptimize.IsEnabled = AdvancedOptimize.IsEnabled = AnnealOptimize.IsEnabled = LearningButton.IsEnabled = true;
            CancelOptimize.Visibility = Visibility.Collapsed;
            if (ReferenceEquals(_editor, editor))
                OrderLength.Text = $"Chạy không {editor.Simulation.TravelLength:0.##} mm.";
        }
    }
    private void ResetOrder_Click(object sender, RoutedEventArgs e) => _editor?.ResetOrder();
}
