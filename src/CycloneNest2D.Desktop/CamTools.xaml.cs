using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamTools : UserControl
{
    internal Func<CamNcexTechnology?>? TechnologyProvider { get; set; }
    internal Func<MainViewModel?>? OrderModelProvider { get; set; }
    internal event Action<CamTool>? StageRequested;
    private CamEditor? _editor;
    private bool _syncing;
    private CamPath? _path;
    private sealed record EdgeRow(CamEdge Edge, bool Merged, string Name, string Sub)
    {
        public string StateText => Merged ? "Đã ghép" : "Chưa ghép";
        public string CheckLabel => $"{(Merged ? "Hủy ghép" : "Ghép")} · {Name} · {Sub}";
    }
    private CamScope Range => (CamScope)Math.Max(0, Scope.SelectedIndex);

    public CamTools()
    {
        InitializeComponent();
        Scope.ItemsSource = ReverseScope.ItemsSource = new[]
        {
            "Đường đang chọn", "Chi tiết đang chọn", "Các chi tiết cùng tên", "Cùng tên và góc xoay", "Toàn tấm"
        };
        Scope.SelectedIndex = 0;
        OrderSelector.ModelProvider = () => OrderModelProvider?.Invoke();
        OrderSelector.PreviewStarting += ResetOptimization;
        _timer.Tick += Advance;
        Unloaded += (_, _) => { Stop(); ResetOptimization(); };
        DataContextChanged += (_, e) =>
        {
            Stop();
            ResetOptimization();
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
                ResetOptimization();
                Scope.SelectedIndex = 0;
                RefreshPanel();
                break;
            case nameof(CamEditor.Revision):
                ResetOptimization();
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
            JointPanel.Visibility = Show(tool == CamTool.Joints && cut);
            LeadPanel.Visibility = Show(tool == CamTool.Leads && cut);
            ScopePanel.Visibility = Show(technology && cut);
            TechNotice.Visibility = Show(technology && !cut);
            TechNoticeText.Text = $"{path.PartLabel} · Chọn lỗ hoặc biên ngoài trên bản vẽ để chỉnh công nghệ.";
            ProfileLabel.Text = LeadProfileLabel.Text =
                $"{editor.Material} · {editor.Thickness:0.###} mm · {(path.Kind == CamPathKind.Hole ? "Lỗ" : "Biên ngoài")}";
            ProfileStatus.Text = LeadProfileStatus.Text = "";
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
                    ManualSelection.Text = $"#{editor.Sequence} · {path.PartLabel} · {editor.Direction}";
                    OrderTravel.Text = $"{editor.Simulation.TravelLength:N1} mm";
                    OrderCut.Text = $"{editor.Simulation.CutLength:N1} mm";
                    OrderState.Text = editor.HasCustomOrder ? "Đã đổi" : "Gốc";
                    break;
                case CamTool.Simulation:
                    SetupPlayback(editor);
                    break;
            }
        }
        finally { _syncing = false; }
    }

    private void StageLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key } && Enum.TryParse(key, out CamTool stage))
            StageRequested?.Invoke(stage);
    }

    private void ManualOrder_Expanded(object sender, RoutedEventArgs e) => DiscardOrderPreview();

    private void ScopeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && _editor != null) UpdateScope();
    }

    private void UpdateScope()
    {
        if (_editor is not { Selected: { } path } editor) return;
        string kind = path.Kind switch { CamPathKind.Hole => "lỗ", CamPathKind.Mark => "nét khắc", _ => "biên ngoài" };
        string target = $"{editor.Targets(Range).Count} {kind}";
        JointTarget.Text = target;
        ScopeLabel.Text = $"{path.PartLabel} · Áp dụng cho {target}.";
        ReverseScopeLabel.Text = $"Đảo chiều {target} trong phạm vi đã chọn.";
    }

    private void DistributionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (JointAmountLabel != null)
            JointAmountLabel.Text = Distribution.SelectedIndex == 1 ? "Bước tối đa (mm)" : "Số điểm";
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

    private void LeadTypeChanged(object sender, SelectionChangedEventArgs e) => RefreshLeadFields();
    private void LeadToggle_Changed(object sender, RoutedEventArgs e) => RefreshLeadFields();
    private void LeadField_Changed(object sender, TextChangedEventArgs e) => RefreshLeadFields();

    private void RefreshLeadFields()
    {
        if (ExitAngle == null) return;
        EntrySizeLabel.Text = EntryType.SelectedIndex == 1 ? "Bán kính (mm)" : "Chiều dài (mm)";
        ExitSizeLabel.Text = ExitType.SelectedIndex == 1 ? "Bán kính (mm)" : "Chiều dài (mm)";
        EntryAngleLabel.Text = EntryType.SelectedIndex == 1 ? "Góc quét (°)" : "Góc tiếp tuyến (°)";
        ExitAngleLabel.Text = ExitType.SelectedIndex == 1 ? "Góc quét (°)" : "Góc tiếp tuyến (°)";
        EntryBody.Visibility = Show(EntryOn.IsChecked == true);
        ExitBody.Visibility = Show(ExitOn.IsChecked == true);
        EntrySummary.Text = Summary(EntryOn, EntryType, EntrySize, EntryAngle);
        ExitSummary.Text = Summary(ExitOn, ExitType, ExitSize, ExitAngle);
        EntryCard.SetResourceReference(Border.BorderBrushProperty, EntryOn.IsChecked == true ? "PrimaryLightBrush" : "AppBorderBrush");
        ExitCard.SetResourceReference(Border.BorderBrushProperty, ExitOn.IsChecked == true ? "PrimaryLightBrush" : "AppBorderBrush");

        static string Summary(CheckBox enabled, ComboBox type, TextBox size, TextBox angle)
        {
            if (enabled.IsChecked != true) return "Tắt";
            double mm = Number(size), degrees = Number(angle);
            if (!(mm > 1e-7) || degrees is not (> 0 and <= 180)) return "Kiểm tra thông số";
            return $"{(type.SelectedIndex == 1 ? "Cung · R" : "Thẳng · ")}{mm:0.###} mm · {degrees:0.##}°";
        }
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
        RefreshLeadFields();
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
        if (_editor == null) return;
        _editor.ApplyLeads(Range, null, null);
        if (string.IsNullOrEmpty(_editor.Error)) DisplayLeads(null, null);
    }

    private void UpdateEdges(CamEditor editor)
    {
        Kerf.Text = Format(editor.Kerf);
        var paths = editor.Paths.ToDictionary(p => p.Id);
        var merged = editor.EnabledEdges.Select(e => e.Id).ToHashSet();
        int remaining = editor.Edges.Count - merged.Count;
        EdgeCountBig.Text = $"{merged.Count}/{editor.Edges.Count}";
        EdgeInfo.Text = editor.Edges.Count == 0
            ? "Không có cạnh thẳng trùng nhau. Kiểm tra khe hở và vị trí hai chi tiết trong Nesting."
            : $"cạnh đã ghép · Giảm {editor.EnabledEdges.Sum(e => e.Length):0.##} mm cắt";
        EdgeNotice.Visibility = Show(remaining > 0 || editor.Kerf > 0);
        EdgeNoticeText.Text = editor.Kerf > 0
            ? $"Bù mạch đang là {editor.Kerf:0.###} mm. Ghi 0 mm để ghép cạnh và xuất NCEX."
            : $"Còn {remaining} đoạn cạnh trùng sẽ bị cắt hai lần. Ghép các cạnh này trước khi xuất NCEX.";
        EdgeList.ItemsSource = editor.Edges.Select((edge, i) => new EdgeRow(edge, merged.Contains(edge.Id),
            $"{paths[edge.FirstId].PartLabel} / {paths[edge.SecondId].PartLabel}",
            $"Cạnh {i + 1} · {edge.Length:0.###} mm")).ToArray();
        EdgeControls.Visibility = Show(editor.Edges.Count > 0);
        UpdateSelectedEdge(editor);
    }

    private void UpdateSelectedEdge(CamEditor editor)
    {
        if (editor.SelectedEdge is not { } edge) { EdgeDetail.Text = ""; return; }
        EdgeList.SelectedItem = EdgeList.Items.OfType<EdgeRow>().FirstOrDefault(row => row.Edge == edge);
        if (EdgeList.SelectedItem != null) EdgeList.ScrollIntoView(EdgeList.SelectedItem);
        ToggleEdge.Content = editor.EnabledEdges.Contains(edge) ? "Hủy ghép cạnh này" : "Ghép cạnh này";
        EdgeDetail.Text = $"{edge.Length:0.###} mm · ({edge.Start.X:0.##}, {edge.Start.Y:0.##}) → ({edge.End.X:0.##}, {edge.End.Y:0.##})";
    }
    private void EdgeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && _editor != null && EdgeList.SelectedItem is EdgeRow row) _editor.SelectedEdge = row.Edge;
    }
    private void EdgeCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_editor is not { } editor || sender is not CheckBox { Tag: CamEdge edge } box) return;
        editor.SelectedEdge = edge;
        editor.ToggleEdge(Number(Kerf));
        // Rejected edits do not raise Revision. Restore the checkbox from the actual plan.
        box.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateTarget();
    }
    private void ToggleEdge_Click(object sender, RoutedEventArgs e) => _editor?.ToggleEdge(Number(Kerf));
    private void Merge_Click(object sender, RoutedEventArgs e) => _editor?.SetAllEdges(true, Number(Kerf));
    private void Unmerge_Click(object sender, RoutedEventArgs e) => _editor?.SetAllEdges(false, Number(Kerf));
    private void Kerf_Click(object sender, RoutedEventArgs e) => _editor?.SetKerf(Number(Kerf));

    private void Up_Click(object sender, RoutedEventArgs e) => _editor?.Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => _editor?.Move(1);
    private void MoveTo_Click(object sender, RoutedEventArgs e) => _editor?.MoveTo(Integer(NewSequence));
    private void ReverseGroup_Click(object sender, RoutedEventArgs e) => _editor?.Reverse(Range);
    private void LockOrder_Click(object sender, RoutedEventArgs e) =>
        _editor?.LockSelectedOrder(((CheckBox)sender).IsChecked == true);
    private void LockStart_Click(object sender, RoutedEventArgs e) =>
        _editor?.LockSelectedStart(((CheckBox)sender).IsChecked == true);
    private void ResetOrder_Click(object sender, RoutedEventArgs e) => _editor?.ResetOrder();
}
