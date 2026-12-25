using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Microsoft.Win32;

namespace CycloneNest2D.Desktop;

public sealed class CamRowNumber : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [string id, IReadOnlyDictionary<string, int> numbers] && numbers.TryGetValue(id, out int n)
            ? n.ToString("00", culture) : "";
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class CamPage : UserControl
{
    private MainViewModel? _model;
    private bool _syncing;
    private bool _showOrder;
    private DispatcherOperation? _refresh;
    private NcexTechnologyProfile? _ncexProfile;
    private string? _profilePath, _profileScope, _technologyKey;
    private bool _defaultProfile;
    public event EventHandler? ReturnToNesting;

    public CamPage()
    {
        InitializeComponent();
        Technology.TechnologyKeyProvider = () => _technologyKey;
        Technology.OrderModelProvider = () => _model;
        Workspace.DataContext = null;
        Side.SizeChanged += (_, _) => Inspector.MaxHeight = Math.Max(90, Side.ActualHeight - 164);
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
            editor.PickingStart = false;
            _showOrder = editor.ShowOrder;
        }
        _model = null;
        Technology.Stop();
        Drawing.Editor = null;
        Workspace.DataContext = null;
        Patterns.ItemsSource = null;
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        // A group switch rebuilds several collections and selection properties together.
        if (args.PropertyName is nameof(MainViewModel.SelectedNestingPattern) or nameof(MainViewModel.SelectedSheetGroup)
            or nameof(MainViewModel.IsStale) or nameof(MainViewModel.IsIdle) or nameof(MainViewModel.SelectedProjectGroup))
        {
            if (_refresh?.Status == DispatcherOperationStatus.Pending) return;
            _refresh = Dispatcher.BeginInvoke(DispatcherPriority.DataBind, Refresh);
        }
    }

    private void Refresh()
    {
        if (_model is not { IsIdle: true } vm) return;
        _syncing = true;
        try
        {
            var patterns = vm.SheetGroups.SelectMany(g => g.Patterns).OrderBy(p => p.Number).ToArray();
            var pattern = vm.SelectedNestingPattern;
            Patterns.ItemsSource = patterns;
            Patterns.SelectedItem = pattern;
            Patterns.IsEnabled = patterns.Length > 0;
            var editor = vm.OpenCam();
            if (editor != null && pattern != null) EnsureNcexProfile(pattern);
            Metadata.Text = pattern == null ? "" :
                $"{pattern.Representative.SizeText}   ·   {pattern.Sheet.Placements.Count} chi tiết   ·   {pattern.Quantity} tấm";
            Metadata.ToolTip = Metadata.Text;
            if (Drawing.Editor != null) _showOrder = Drawing.Editor.ShowOrder;
            if (editor != null) editor.ShowOrder = _showOrder;
            Drawing.Editor = editor;
            Workspace.DataContext = editor;
            if (editor != null) UpdateTool(editor.Tool);
            Check.IsEnabled = ExportNcex.IsEnabled = NcexTechnology.IsEnabled = editor != null;
            Workspace.Visibility = editor == null ? Visibility.Collapsed : Visibility.Visible;
            Empty.Visibility = editor == null ? Visibility.Visible : Visibility.Collapsed;
            EmptyTitle.Text = pattern == null ? "Chưa có mẫu tấm" : "Mẫu chưa sẵn sàng";
            EmptyText.Text = WarningText.Text = vm.Cam.Message;
            Warning.Visibility = string.IsNullOrEmpty(vm.Cam.Message) ? Visibility.Collapsed : Visibility.Visible;
            // Wait for both data bindings and the virtualized list's first layout.
            if (editor != null) Dispatcher.InvokeAsync(RevealSelection, DispatcherPriority.Loaded);
        }
        finally { _syncing = false; }
    }

    internal void UpdatePalette()
    {
        var colors = Drawing.Legend;
        CutKey.Stroke = colors.Cut;
        MarkKey.Stroke = colors.Mark;
        LeadKey.Foreground = new System.Windows.Media.SolidColorBrush(Drawing.Dark || ThemePalette.IsDark ?
            System.Windows.Media.Color.FromRgb(195, 149, 255) : System.Windows.Media.Color.FromRgb(118, 59, 208));
        StartKey.Fill = colors.Start;
        Legend.Background = colors.Sheet;
        TextElement.SetForeground(Legend, colors.Text);
        Drawing.InvalidateVisual();
    }

    private void Frame_Changed(object sender, EventArgs e) => Drawing.RefreshSimulation();

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (Drawing.Editor is not { } editor || sender is not ToggleButton { Tag: CamTool tool }) return;
        editor.Tool = tool == editor.Tool ? CamTool.Select : tool;
        UpdateTool(editor.Tool);
    }

    private void UpdateTool(CamTool tool)
    {
        foreach (var button in ToolsBar.Children.OfType<ToggleButton>())
            if (button.Tag is CamTool mode) button.IsChecked = mode == tool;
        SelectedInfo.Visibility = tool is CamTool.Edges or CamTool.Simulation ? Visibility.Collapsed : Visibility.Visible;
        PathInfo.Visibility = tool == CamTool.Select ? Visibility.Visible : Visibility.Collapsed;
        Technology.Visibility = tool == CamTool.Select ? Visibility.Collapsed : Visibility.Visible;
        Details.ScrollToTop();
    }

    private void Patterns_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _model is not { IsIdle: true } model ||
            Patterns.SelectedItem is not NestingPatternItem pattern) return;
        model.SelectedNestingPattern = pattern;
    }

    private void Paths_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && PathList.SelectedItem is CamPath)
            Dispatcher.InvokeAsync(RevealSelection, DispatcherPriority.Loaded);
    }

    private void PathList_SizeChanged(object sender, SizeChangedEventArgs e) =>
        Dispatcher.InvokeAsync(RevealSelection, DispatcherPriority.ContextIdle);

    private void RevealSelection()
    {
        if (Drawing.Editor?.DisplayPath is { } selected && PathList.Items.Contains(selected))
            PathList.ScrollIntoView(selected);
    }

    private void Paths_DoubleClick(object sender, MouseButtonEventArgs e) => Drawing.FocusSelection();
    private void Nesting_Click(object sender, RoutedEventArgs e) => ReturnToNesting?.Invoke(this, EventArgs.Empty);
    private void Reverse_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Reverse();
    private void Reset_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.ResetSelected();
    private void Undo_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Redo();
    private void Up_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Drawing.Editor?.Move(1);
    private void Parts_Click(object sender, RoutedEventArgs e) => Drawing.FitParts();
    private void Sheet_Click(object sender, RoutedEventArgs e) => Drawing.FitSheet();
    private void Focus_Click(object sender, RoutedEventArgs e) => Drawing.FocusSelection();
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Drawing.ZoomBy(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Drawing.ZoomBy(0.8);

    private void Dark_Click(object sender, RoutedEventArgs e)
    {
        Drawing.Dark = DarkMode.IsChecked == true;
        UpdatePalette();
    }

    internal bool HandleShortcut(KeyEventArgs e)
    {
        if (Drawing.Editor is not { } editor || Patterns.IsDropDownOpen) return false;
        if (e.Key == Key.Escape && editor.PickingStart)
        {
            editor.PickingStart = false;
            return true;
        }
        if (Keyboard.FocusedElement is TextBoxBase) return false;
        if (e.Key == Key.Escape && editor.Tool != CamTool.Select)
        {
            editor.Tool = CamTool.Select;
            UpdateTool(editor.Tool);
            return true;
        }
        if (e.Key == Key.Delete && editor.Tool == CamTool.Joints && editor.SelectedJoint >= 0)
        {
            editor.RemoveJoint(editor.SelectedJoint);
            return true;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Z or Key.Y)) return false;
        if (e.Key == Key.Z) editor.Undo();
        else editor.Redo();
        return true;
    }

    private void Review_Click(object sender, RoutedEventArgs e) => ReviewPattern(export: false);
    private void ExportNcex_Click(object sender, RoutedEventArgs e) => ReviewPattern(export: true);
    private static string ProfileScope(NestingPatternItem pattern) =>
        FormattableString.Invariant($"{pattern.Material?.Trim().ToUpperInvariant()}|{pattern.Thickness:R}");

    private static string TechnologyKey(string path, NcexTechnologyProfile profile)
    {
        using var stream = File.OpenRead(path);
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        return FormattableString.Invariant($"{hash}:{profile.CutLayer}:{profile.MarkLayer?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
    }

    private bool EnsureNcexProfile(NestingPatternItem pattern)
    {
        if (!_defaultProfile && _ncexProfile != null && _profileScope == ProfileScope(pattern)) return true;
        string path = NcexDefaultTechnology.ReferencePath(AppContext.BaseDirectory);
        try
        {
            var profile = NcexDefaultTechnology.Load(path);
            _technologyKey = TechnologyKey(path, profile);
            _ncexProfile = profile;
            _profilePath = path;
            _profileScope = null;
            _defaultProfile = true;
            NcexTechnologyLabel.Text = $"Công nghệ · {Path.GetFileNameWithoutExtension(path)}";
            NcexTechnology.ToolTip = $"{path} · Cut 0 · Mark 1. Xác nhận thông số phù hợp máy và vật liệu trước khi sử dụng.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Xml.XmlException or ArgumentException or NotSupportedException)
        {
            _ncexProfile = null;
            _profilePath = _profileScope = _technologyKey = null;
            _defaultProfile = true;
            NcexTechnologyLabel.Text = "Công nghệ · chưa nạp";
            NcexTechnology.ToolTip = $"Không nạp được {path}. {ex.Message} Chọn NCEX khác bằng nút này.";
            return false;
        }
    }

    private void NcexTechnology_Click(object sender, RoutedEventArgs e)
    {
        if (_model?.SelectedNestingPattern is { } pattern && Drawing.Editor is { } editor &&
            Window.GetWindow(this) is { } owner) LoadNcexProfile(owner, pattern, editor);
    }

    private bool LoadNcexProfile(Window owner, NestingPatternItem pattern, CamEditor editor)
    {
        var file = new OpenFileDialog
        {
            Title = "Chọn NCEX tham chiếu có công nghệ đã xác nhận",
            Filter = "Bodor Thinker (*.ncex)|*.ncex",
            CheckFileExists = true
        };
        if (file.ShowDialog(owner) != true) return false;
        try
        {
            var template = NcexTechnologyTemplate.Load(file.FileName);
            string context = $"{pattern.Material ?? "Chưa phân loại"} · {pattern.Thickness:0.###} mm\n{Path.GetFileName(file.FileName)}";
            var dialog = new NcexProfileDialog(owner, template, context, editor.Paths.Any(p => p.Kind == CamPathKind.Mark));
            if (dialog.ShowDialog() != true || dialog.Profile == null) return false;
            string key = TechnologyKey(file.FileName, dialog.Profile);
            _ncexProfile = dialog.Profile;
            _technologyKey = key;
            _profilePath = file.FileName;
            _profileScope = ProfileScope(pattern);
            _defaultProfile = false;
            NcexTechnologyLabel.Text = $"Công nghệ · {Path.GetFileNameWithoutExtension(file.FileName)}";
            NcexTechnology.ToolTip = $"Công nghệ {_profilePath} · Cut {_ncexProfile.CutLayer} · Mark {_ncexProfile.MarkLayer?.ToString() ?? "—"}";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Xml.XmlException or ArgumentException or NotSupportedException)
        {
            ConfirmationDialog.Error(owner, "Không thể nạp công nghệ NCEX", ex.Message);
            return false;
        }
    }

    private void ReviewPattern(bool export)
    {
        if (_model is not { IsIdle: true, SelectedNestingPattern: { } pattern } model ||
            Drawing.Editor is not { } editor || Window.GetWindow(this) is not { } owner) return;
        editor.PickingStart = false;
        Technology.Stop();
        try
        {
            var issues = NcexExportService.Check(model, editor);
            if (issues.Count > 0)
            {
                var message = string.Join("\n", issues.Take(5));
                if (issues.Count > 5) message += $"\nVà {issues.Count - 5} vấn đề khác.";
                ConfirmationDialog.Warn(owner, "Cần kiểm tra lại mẫu gia công", message);
                return;
            }
            var edits = editor.Edits.Values;
            int leads = edits.Sum(x => (x.LeadIn == null ? 0 : 1) + (x.LeadOut == null ? 0 : 1));
            string material = string.IsNullOrWhiteSpace(pattern.Material) ? "Chưa phân loại" : pattern.Material.Trim();
            var summary = $"{pattern.Name}   ·   {pattern.Quantity} tấm\n" +
                $"{material} · {pattern.Thickness:0.###} mm · {pattern.Representative.SizeText}\n" +
                $"{editor.Summary}\n" +
                $"{edits.Sum(x => x.Joints?.Count ?? 0)} M-Joint · {leads} râu cắt · {editor.EnabledEdges.Count} cạnh chung\n" +
                $"Mô phỏng mỗi tấm · Cắt {editor.Simulation.CutLength:0.#} mm · Chạy không {editor.Simulation.TravelLength:0.#} mm";
            if (pattern.HasModifiedSheets) summary += $"\n{pattern.ModifiedLabel} trong Nesting.";
            if (export) SaveNcex(owner, model, editor, pattern, summary);
            else ConfirmationDialog.Inform(owner, "Kiểm tra mẫu · Bodor Thinker 3.0", summary +
                "\n\nChưa phát hiện lỗi hình học trong phạm vi kiểm tra. Hãy kiểm tra công nghệ Cut và Mark đã chọn. " +
                "Ctrl+S lưu kế hoạch vào dự án.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or NotSupportedException or InvalidOperationException or ArgumentException or Win32Exception)
        {
            ConfirmationDialog.Error(owner, export ? "Không thể xuất NCEX" : "Không thể kiểm tra mẫu", ex.Message);
        }
    }

    private void SaveNcex(Window owner, MainViewModel model, CamEditor editor,
        NestingPatternItem pattern, string summary)
    {
        bool needsMark = editor.Paths.Any(p => p.Kind == CamPathKind.Mark);
        if (!EnsureNcexProfile(pattern) || needsMark && _ncexProfile?.MarkLayer == null)
        {
            if (!LoadNcexProfile(owner, pattern, editor)) return;
        }
        var profile = _ncexProfile!;
        const string extension = ".ncex";
        var dialog = new SaveFileDialog
        {
            Title = "Xuất mẫu gia công cho Bodor Thinker 3.0",
            Filter = "Bodor Thinker (*.ncex)|*.ncex",
            DefaultExt = extension,
            AddExtension = true,
            FileName = ExportService.SafeFileName(pattern.Name) + extension,
            InitialDirectory = Path.GetDirectoryName(model.ProjectPath) ?? "",
            // Confirm the final path together with the offline-only warning.
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(owner) != true) return;
        string path = dialog.FileName;
        if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) path += extension;
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(_profilePath!), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Chọn tệp xuất khác NCEX tham chiếu.");
        bool overwrite = File.Exists(path);
        string message = summary + $"\n\nCông nghệ {_profilePath}\nCut {profile.CutLayer} · Mark {profile.MarkLayer?.ToString() ?? "—"}\n" +
            "Hãy xác nhận công nghệ phù hợp với máy và vật liệu. Kiểm tra biên dịch, hình học và thứ tự trong Thinker trước khi sử dụng.\n\n" + path;
        bool confirmed = overwrite
            ? ConfirmationDialog.ConfirmDestructive(owner, "Ghi đè tệp NCEX hiện có?", message, "Ghi đè")
            : ConfirmationDialog.ConfirmWarning(owner, "Xuất NCEX với công nghệ đã chọn", message, "Xuất NCEX");
        if (!confirmed) return;
        NcexExportService.Export(model, editor, path, overwrite, profile);
        ConfirmationDialog.Inform(owner, "Đã xuất NCEX", $"{path}\n\nĐã kèm công nghệ đã chọn. " +
            "Kiểm tra biên dịch và thứ tự trong Bodor Thinker 3.0 trước khi sử dụng.");
    }
}
