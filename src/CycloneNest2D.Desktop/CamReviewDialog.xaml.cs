using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CycloneNest2D.Core;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamReviewDialog : Window
{
    private readonly MainViewModel _model;
    private readonly NestingPatternItem _pattern;
    private readonly CamEditor _editor;
    private readonly Func<Window, CamNcexTechnology?> _loadTechnology;
    private readonly Func<Window, string, string?, string?> _pickDestination;
    private readonly string _suggestedName;
    private readonly int _revision;
    private CamNcexTechnology? _technology;
    private string? _destination;
    internal CamTool? RequestedStage { get; private set; }

    internal CamReviewDialog(Window owner, MainViewModel model, NestingPatternItem pattern, CamEditor editor,
        CamNcexTechnology? technology, string? technologyError, Func<Window, CamNcexTechnology?> loadTechnology,
        Func<Window, string, string?, string?> pickDestination, bool focusDestination, bool pendingOrder)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 36);
        UiMotion.AnimateDialog(this);
        (_model, _pattern, _editor, _technology, _loadTechnology) = (model, pattern, editor, technology, loadTechnology);
        _pickDestination = pickDestination;
        _revision = editor.Revision;
        PreviewNotice.Visibility = pendingOrder ? Visibility.Visible : Visibility.Collapsed;
        _suggestedName = ExportService.SafeFileName(pattern.Name) + ".ncex";
        OutputPath.Text = _suggestedName;
        PatternLabel.Text = $"{pattern.Name} · {pattern.Quantity} tấm · {pattern.Representative.SizeText} · " +
            $"{(string.IsNullOrWhiteSpace(pattern.Material) ? "Chưa phân loại" : pattern.Material)} · {pattern.Thickness:0.###} mm";
        var counts = CamStatistics.From(editor);
        CutCount.Text = (counts.Outer + counts.Holes).ToString();
        MarkCount.Text = counts.Marks.ToString();
        JointCount.Text = counts.Joints.ToString();
        LeadCount.Text = counts.Leads.ToString();
        PlanSummary.Text = $"{editor.Summary} · {editor.EnabledEdges.Count} cạnh chung" +
            (pattern.HasModifiedSheets ? $"\n{pattern.ModifiedLabel} trong Nesting." : "");
        TechnologyLayers.Text = technologyError ?? "Chọn tệp NCEX đã xác nhận cho máy và vật liệu này.";
        Review();
        FocusManager.SetFocusedElement(this, technology == null ? LoadTechnology :
            focusDestination && Export.IsEnabled ? Browse : Dismiss);
    }

    internal static IReadOnlyList<CamReviewIssue> Collect(MainViewModel model, CamEditor editor, CamNcexTechnology? technology)
    {
        try { return NcexExportService.Review(model, editor, technology?.Profile); }
        catch (Exception ex) when (CamPage.IsNcexError(ex))
        {
            return [new($"Không thể kiểm tra mẫu. {ex.Message}")];
        }
    }

    private bool Review()
    {
        TechnologyName.Text = _technology == null ? "Chưa nạp công nghệ" : Path.GetFileName(_technology.Path);
        TechnologyName.ToolTip = _technology?.Path;
        if (_technology != null)
            TechnologyLayers.Text = $"{_technology.Layers} · {(_technology.Scope == null ? "Mặc định đi kèm" : "Tệp tham chiếu đã chọn")}";
        LoadTechnology.Content = _technology == null ? "Chọn tệp…" : "Chọn tệp khác…";
        IReadOnlyList<CamReviewIssue> issues = _editor.Revision != _revision || !ReferenceEquals(_model.SelectedNestingPattern, _pattern)
            ? [new("Mẫu hoặc kế hoạch đã thay đổi. Hãy đóng bảng rà soát và mở lại.")]
            : Collect(_model, _editor, _technology);
        Issues.ItemsSource = issues;
        Ready.Visibility = issues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Export.IsEnabled = issues.Count == 0 && _technology != null;
        FooterStatus.Text = issues.Count > 0 ? $"Còn {issues.Count} mục cần xem lại trước khi xuất."
            : _destination == null ? "Chọn nơi lưu để xuất NCEX." : "Sẵn sàng xác nhận và xuất NCEX.";
        return Export.IsEnabled;
    }

    private void Technology_Click(object sender, RoutedEventArgs e)
    {
        if (_loadTechnology(this) is not { } technology) return;
        _technology = technology;
        ErrorText.Visibility = Visibility.Collapsed;
        if (_destination != null)
        {
            try { ValidatePath(_destination); }
            catch (Exception ex) when (CamPage.IsNcexError(ex))
            {
                _destination = null;
                OutputPath.Text = _suggestedName;
                ShowError(ex.Message);
            }
        }
        Review();
    }

    private void Jump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CamTool stage }) return;
        RequestedStage = stage;
        Close();
    }

    private string ValidatePath(string path) => NcexExportService.ValidateDestination(path, _technology?.Path,
        NcexDefaultTechnology.ReferencePath(AppContext.BaseDirectory));

    private void Browse_Click(object sender, RoutedEventArgs e) => ChooseFile();

    private bool ChooseFile()
    {
        try
        {
            string? selected = _pickDestination(this, _destination == null ? _suggestedName : Path.GetFileName(_destination),
                Path.GetDirectoryName(_destination ?? _model.ProjectPath));
            if (selected == null) return false;
            _destination = ValidatePath(selected);
            OutputPath.Text = _destination;
            OutputPath.ScrollToEnd();
            ErrorText.Visibility = Visibility.Collapsed;
            return Review();
        }
        catch (Exception ex) when (CamPage.IsNcexError(ex))
        {
            _destination = null;
            OutputPath.Text = _suggestedName;
            Review();
            ShowError(ex.Message);
            return false;
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!Review() || _technology is not { } tech) return;
            if (_destination == null && !ChooseFile()) return;
            if (_destination == null) return;
            string path = ValidatePath(_destination);
            bool overwrite = File.Exists(path);
            var sim = _editor.Simulation;
            string message = $"{PatternLabel.Text}\n{PlanSummary.Text}\n" +
                (PreviewNotice.IsVisible ? "Chỉ xuất kế hoạch đã áp dụng. Phương án xem trước sẽ không được ghi.\n" : "") +
                $"{JointCount.Text} M-Joint · {LeadCount.Text} râu cắt\n" +
                $"Mỗi tấm · Cắt {sim.CutLength:0.##} mm · Chạy không {sim.TravelLength:0.##} mm\n\n" +
                $"Công nghệ: {tech.Path}\n{tech.Layers}\n" +
                "Xác nhận công nghệ phù hợp với máy, vật liệu và độ dày. Kiểm tra trong Bodor Thinker 3.0 ngoại tuyến trước khi sử dụng.\n\n" +
                $"Tệp xuất: {path}";
            bool confirmed = overwrite
                ? ConfirmationDialog.ConfirmDestructive(this, "Ghi đè tệp NCEX hiện có?", message, "Ghi đè")
                : ConfirmationDialog.ConfirmWarning(this, "Xác nhận công nghệ và xuất NCEX", message, "Xuất NCEX");
            if (!confirmed || !Review()) return;
            NcexExportService.Export(_model, _editor, path, overwrite, tech.Profile);
            ErrorText.Visibility = Export.Visibility = Visibility.Collapsed;
            Browse.IsEnabled = LoadTechnology.IsEnabled = false;
            FooterStatus.Text = "Đã xuất NCEX. Hãy đối chiếu tệp trong Bodor Thinker 3.0 ngoại tuyến.";
            FooterStatus.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
            Dismiss.Content = "Đóng";
            Dismiss.Focus();
        }
        catch (Exception ex) when (CamPage.IsNcexError(ex))
        {
            Review();
            ShowError($"Chưa xuất được NCEX. {ex.Message}");
        }
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
        ErrorText.BringIntoView();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
