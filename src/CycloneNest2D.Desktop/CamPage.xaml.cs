using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal sealed class CamStepItem(CamTool tool, string name, string sub, string icon, string description) : ObservableObject
{
    public CamTool Tool => tool;
    public int Number => (int)tool + 1;
    public string Name => name;
    public string Sub => sub;
    internal string Icon => icon;
    internal string Description => description;
    public bool Active { get; private set; }
    public bool Done { get; private set; }
    public bool Alert { get; private set; }
    public string Badge { get; private set; } = "";
    public string Tip { get; private set; } = "";

    internal void Update(CamTool current, string badge, string tip, bool done, bool alert = false)
    {
        (Active, Badge, Tip, Done, Alert) = (tool == current, badge, tip, done, alert);
        OnPropertyChanged(string.Empty);
    }
}

public partial class CamPage : UserControl
{
    private readonly CamStepItem[] _stages =
    [
        new(CamTool.Select, "Chọn chi tiết", "đường & điểm đầu", "IcSearch",
            "Chọn đường cắt hoặc nét khắc trên bản vẽ hay trong danh sách để xem và chỉnh điểm đầu."),
        new(CamTool.Joints, "M-Joint", "điểm giữ phôi", "IcJoint",
            "Điểm giữ phôi giúp chi tiết không bị kéo hay rung khi cắt."),
        new(CamTool.Leads, "Râu cắt", "vào / ra", "IcLeads",
            "Râu vào và râu ra giúp mũi cắt vào và rời biên êm hơn, giảm vết cháy ở lỗ."),
        new(CamTool.Edges, "Chung cạnh", "ghép cạnh trùng", "IcTarget",
            "Hai chi tiết đặt sát nhau có thể dùng chung một đoạn cắt. Kiểm tra các cạnh trùng trước khi ghép."),
        new(CamTool.Order, "Thứ tự cắt", "tối ưu chạy không", "IcBolt",
            "Chọn hướng sắp xếp để xem trước trên bản vẽ. So sánh quãng chạy không trước khi áp dụng."),
        new(CamTool.Simulation, "Mô phỏng", "xem trước đường chạy", "IcPlay",
            "Chạy thử hành trình để kiểm tra hướng cắt, râu cắt và điểm giữ phôi trước khi xuất NCEX.")
    ];

    private MainViewModel? _model;
    private DispatcherOperation? _refresh;
    private bool _syncing, _simulationOpened;
    private CamStatistics _stats;
    private GridLength _panelWidth = new(372);
    public event EventHandler? ReturnToNesting;

    public CamPage()
    {
        InitializeComponent();
        Workspace.DataContext = null;
        StepStrip.ItemsSource = _stages;
        Drawing.ZoomChanged += ratio => ZoomText.Text = ratio < .01 ? "<1%" : $"{ratio * 100:0}%";
        Technology.TechnologyProvider = () => _technology;
        Technology.OrderModelProvider = () => _model;
        Technology.StageRequested += GoToStage;
        Technology.OrderSelector.PreviewChanged += OrderPreviewChanged;
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || _model != null) return;
        _model = vm;
        vm.PropertyChanged += ModelChanged;
        UpdatePalette();
        Refresh();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _refresh?.Abort();
        if (_model != null) _model.PropertyChanged -= ModelChanged;
        if (Drawing.Editor is { } editor)
        {
            editor.PropertyChanged -= EditorChanged;
            editor.PickingStart = false;
        }
        _model = null;
        Technology.Stop();
        Drawing.Editor = null;
        Workspace.DataContext = null;
        Patterns.ItemsSource = null;
        PathList.ItemsSource = null;
        _rows = [];
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        // Khi chuyển nhóm, danh sách tấm và lựa chọn phát thông báo riêng.
        if (args.PropertyName is nameof(MainViewModel.SelectedNestingPattern) or nameof(MainViewModel.SelectedSheetGroup)
            or nameof(MainViewModel.IsStale) or nameof(MainViewModel.IsIdle) or nameof(MainViewModel.SelectedProjectGroup))
        {
            if (_refresh?.Status == DispatcherOperationStatus.Pending) return;
            _refresh = Dispatcher.BeginInvoke(DispatcherPriority.DataBind, Refresh);
        }
    }

    private void Refresh()
    {
        if (_model is not { IsIdle: true } model)
        {
            Technology.Stop();
            Technology.DiscardOrderPreview();
            return;
        }
        _syncing = true;
        try
        {
            var patterns = model.SheetGroups.SelectMany(g => g.Patterns).OrderBy(p => p.Number).ToArray();
            var pattern = model.SelectedNestingPattern;
            Patterns.ItemsSource = patterns;
            Patterns.SelectedItem = pattern;
            Patterns.IsEnabled = patterns.Length > 0;
            var editor = model.OpenCam();
            if (editor != null && pattern != null) EnsureNcexProfile(pattern);
            StockInfo.Visibility = pattern == null ? Visibility.Collapsed : Visibility.Visible;
            Metadata.Text = pattern == null ? "" :
                $"{(string.IsNullOrWhiteSpace(pattern.Material) ? "Chưa phân loại" : pattern.Material)} {pattern.Thickness:0.###} mm  ·  {pattern.Representative.SizeText}  ·  " +
                $"{pattern.Sheet.Placements.Count} chi tiết  ·  {pattern.Quantity} tấm";
            Metadata.ToolTip = Metadata.Text;
            if (!ReferenceEquals(Drawing.Editor, editor))
            {
                if (Drawing.Editor is { } previous)
                {
                    previous.PropertyChanged -= EditorChanged;
                    previous.PickingStart = false;
                }
                _simulationOpened = false;
                _rows = [];
                PathList.ItemsSource = null;
                if (editor != null) editor.PropertyChanged += EditorChanged;
                Drawing.Editor = editor;
                Workspace.DataContext = editor;
            }
            ExportNcex.IsEnabled = StatusPill.IsEnabled = editor != null;
            Workspace.Visibility = editor == null ? Visibility.Collapsed : Visibility.Visible;
            Empty.Visibility = editor == null ? Visibility.Visible : Visibility.Collapsed;
            EmptyTitle.Text = pattern == null ? "Chưa có mẫu tấm" : "Mẫu chưa sẵn sàng";
            EmptyText.Text = WarningText.Text = model.Cam.Message;
            Warning.Visibility = string.IsNullOrEmpty(model.Cam.Message) ? Visibility.Collapsed : Visibility.Visible;
            DarkMode.IsChecked = Drawing.Dark;
            if (editor != null)
            {
                RefreshPlan(editor);
                UpdateTool(editor);
            }
            else
            {
                StatusText.Text = pattern == null ? "Chưa có mẫu" : "Chưa sẵn sàng";
                StatusPill.ToolTip = null;
            }
        }
        finally { _syncing = false; }
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing || sender is not CamEditor editor || !ReferenceEquals(editor, Drawing.Editor)) return;
        switch (e.PropertyName)
        {
            case nameof(CamEditor.Tool):
                UpdateTool(editor);
                break;
            case nameof(CamEditor.Selected):
            case nameof(CamEditor.PickingStart):
                UpdateSelectInfo(editor);
                if (editor.Tool == CamTool.Select) Dispatcher.InvokeAsync(RevealSelection, DispatcherPriority.Loaded);
                break;
            case nameof(CamEditor.Revision):
                _simulationOpened = editor.Tool == CamTool.Simulation;
                RefreshPlan(editor);
                UpdateStageStrip(editor);
                if (editor.Tool == CamTool.Select) ShowPaths(editor);
                break;
        }
    }

    private void RefreshPlan(CamEditor editor)
    {
        _stats = CamStatistics.From(editor);
        _rows = [];
        PathList.ItemsSource = null;
        AllCount.Text = editor.Paths.Count.ToString();
        OuterCount.Text = _stats.Outer.ToString();
        HoleCount.Text = _stats.Holes.ToString();
        MarkCount.Text = _stats.Marks.ToString();
        UpdateStatus(editor);
    }

    internal void UpdatePalette()
    {
        var colors = Drawing.Legend;
        CanvasFrame.Background = colors.Outside;
        CutKey.Stroke = colors.Cut;
        MarkKey.Stroke = colors.Mark;
        LeadKey.Foreground = colors.Lead;
        SelectedKey.Foreground = colors.Selected;
        StartKey.Fill = colors.Start;
        Legend.Background = colors.Sheet;
        TextElement.SetForeground(Legend, colors.Text);
        Drawing.InvalidateVisual();
    }

    private void StepStrip_SizeChanged(object sender, SizeChangedEventArgs e) =>
        StepStrip.Tag = e.NewSize.Width < 1110 ? "Compact" : null;

    private void CanvasFrame_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 600;
        Grid.SetRow(CanvasHint, narrow ? 1 : 0);
        Grid.SetColumnSpan(CanvasHint, narrow ? 2 : 1);
        CanvasHint.Margin = narrow ? new Thickness(0, 4, 0, 0) : default;
        bool stacked = e.NewSize.Width < 680;
        Grid.SetRow(Timeline, stacked ? 1 : 0);
        Grid.SetColumn(Timeline, stacked ? 0 : 2);
        Grid.SetColumnSpan(Timeline, stacked ? 4 : 1);
        Grid.SetColumnSpan(PlaybackInfo, stacked ? 2 : 1);
        bool shortPanel = e.NewSize.Height < 610;
        SelectionTip.Visibility = PanelSub.Visibility = shortPanel ? Visibility.Collapsed : Visibility.Visible;
        SelectedNote.Visibility = e.NewSize.Height < 500 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Stage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: CamTool tool } button)
        {
            GoToStage(tool);
            button.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
        }
    }

    private void GoToStage(CamTool tool)
    {
        if (Drawing.Editor is not { } editor) return;
        if (ShowPanel.IsChecked != true) SetPanelVisible(true);
        if (editor.Tool != tool) editor.Tool = tool;
        else if (tool == CamTool.Select) SelectPanel.ScrollToTop();
        else Details.ScrollToTop();
        if (tool is CamTool.Order or CamTool.Simulation && Keyboard.FocusedElement is ButtonBase { IsMouseOver: true })
            Drawing.Focus();
    }

    private void UpdateTool(CamEditor editor)
    {
        var tool = editor.Tool;
        if (tool == CamTool.Simulation) _simulationOpened = true;
        SelectPanel.Visibility = tool == CamTool.Select ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = tool == CamTool.Select ? Visibility.Collapsed : Visibility.Visible;
        Details.ScrollToTop();
        if (tool == CamTool.Select)
        {
            SelectPanel.ScrollToTop();
            ShowPaths(editor);
        }
        if (tool == CamTool.Simulation) ShowSimulationFrame(editor);
        else if (tool != CamTool.Order || !_showingPreview) PlaybackDock.Visibility = Visibility.Collapsed;
        SelectedKey.Visibility = tool == CamTool.Simulation ? Visibility.Collapsed : Visibility.Visible;
        UpdateStageStrip(editor);
        int index = (int)tool;
        var stage = _stages[index];
        PanelTitle.Text = stage.Name;
        PanelIcon.Data = (Geometry)FindResource(stage.Icon);
        PanelSub.Text = stage.Description;
        PrevStage.Visibility = index > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (index > 0) PrevStage.Content = $"← {_stages[index - 1].Name}";
        bool last = index == _stages.Length - 1;
        NextStage.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
        if (!last) NextStage.Content = $"{_stages[index + 1].Name} →";
        ReviewFoot.Visibility = last ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateStageStrip(CamEditor editor)
    {
        int edges = editor.Edges.Count, merged = editor.EnabledEdges.Count;
        int remaining = edges - merged;
        var tool = editor.Tool;
        bool ordered = editor.HasCustomOrder;
        string count = editor.Paths.Count.ToString();
        _stages[(int)CamTool.Select].Update(tool, count, $"{count} đường gia công", true);
        _stages[(int)CamTool.Joints].Update(tool, _stats.Joints.ToString(), $"{_stats.Joints} điểm giữ phôi", _stats.Joints > 0);
        _stages[(int)CamTool.Leads].Update(tool, _stats.Leads.ToString(), $"{_stats.Leads} râu cắt", _stats.Leads > 0);
        _stages[(int)CamTool.Edges].Update(tool, $"{merged}/{edges}",
            editor.Kerf > 0 ? $"Bù mạch {editor.Kerf:0.###} mm · Cần đặt về 0 mm để xuất NCEX" :
            edges == 0 ? "Không có cạnh trùng" : remaining > 0 ? $"Còn {remaining} cạnh chưa ghép" : "Đã ghép tất cả cạnh trùng",
            remaining == 0 && editor.Kerf == 0, remaining > 0 || editor.Kerf > 0);
        _stages[(int)CamTool.Order].Update(tool, ordered ? "đã đổi" : "gốc", ordered ? "Đã đổi thứ tự" : "Thứ tự gốc", ordered);
        _stages[(int)CamTool.Simulation].Update(tool, "▶", _simulationOpened ? "Đã mở mô phỏng" : "Chưa mở mô phỏng", _simulationOpened);
        PanelCount.Text = tool is CamTool.Joints or CamTool.Leads or CamTool.Edges ? _stages[(int)tool].Badge : count;
    }

    private void SetPanelVisible(bool visible)
    {
        if (!visible) _panelWidth = SideColumn.Width;
        Side.Visibility = SideSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        SideColumn.MinWidth = visible ? 320 : 0;
        SideColumn.Width = visible ? _panelWidth : new GridLength(0);
        SplitterColumn.Width = new GridLength(visible ? 9 : 0);
        ShowPanel.IsChecked = visible;
    }

    private void ShowPanel_Click(object sender, RoutedEventArgs e) => SetPanelVisible(ShowPanel.IsChecked == true);
    private void Patterns_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && _model is { IsIdle: true } model && Patterns.SelectedItem is NestingPatternItem pattern)
            model.SelectedNestingPattern = pattern;
    }

    private void Nesting_Click(object sender, RoutedEventArgs e) => ReturnToNesting?.Invoke(this, EventArgs.Empty);
    private void Reverse_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Reverse();
    private void Reset_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.ResetSelected();
    private void Undo_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Redo();
    private void Parts_Click(object sender, RoutedEventArgs e) => Drawing.FitParts();
    private void Sheet_Click(object sender, RoutedEventArgs e) => Drawing.FitSheet();
    private void Focus_Click(object sender, RoutedEventArgs e) => Drawing.FocusSelection();
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Drawing.ZoomBy(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Drawing.ZoomBy(0.8);

    private void PrevStage_Click(object sender, RoutedEventArgs e)
    {
        if (Drawing.Editor is { } editor && (int)editor.Tool > 0) GoToStage(editor.Tool - 1);
    }

    private void NextStage_Click(object sender, RoutedEventArgs e)
    {
        if (Drawing.Editor is { } editor && (int)editor.Tool < _stages.Length - 1) GoToStage(editor.Tool + 1);
    }

    private void Dark_Click(object sender, RoutedEventArgs e)
    {
        Drawing.Dark = DarkMode.IsChecked == true;
        UpdatePalette();
    }

    internal bool HandleShortcut(KeyEventArgs e)
    {
        if (Drawing.Editor is not { } editor || Patterns.IsDropDownOpen || Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true })
            return false;
        if (e.Key == Key.Escape && editor.PickingStart)
        {
            editor.PickingStart = false;
            return true;
        }
        if (Keyboard.FocusedElement is TextBoxBase) return false;
        if (e.Key == Key.Escape && editor.Tool != CamTool.Select)
        {
            if (editor.Tool == CamTool.Order && Technology.CancelRunningOrder()) return true;
            GoToStage(CamTool.Select);
            return true;
        }
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && PlaybackDock.IsVisible &&
            Keyboard.FocusedElement is not (ComboBox or ButtonBase))
        {
            if (!e.IsRepeat) TogglePlayback();
            return true;
        }
        if (e.Key == Key.Delete && editor.Tool == CamTool.Joints && editor.SelectedJoint >= 0)
        {
            editor.RemoveJoint(editor.SelectedJoint);
            return true;
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z)
        {
            editor.Redo();
            return true;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Z or Key.Y)) return false;
        if (e.Key == Key.Z) editor.Undo();
        else editor.Redo();
        return true;
    }
}
