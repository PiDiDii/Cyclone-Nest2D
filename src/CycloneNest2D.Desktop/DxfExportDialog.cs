using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CycloneNest2D.Core;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal sealed class DxfExportDialog : Window
{
    private readonly ComboBox _version;
    private readonly ComboBox _layout;
    private readonly StackPanel _combinedStrip = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer _combinedScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ComboBox _materialGroup;
    private IReadOnlyList<NestingPatternItem> _patterns = Array.Empty<NestingPatternItem>();
    private readonly SheetThumbnailView _preview;
    private readonly TextBlock _pageCount;
    private readonly TextBox _partLayer;
    private readonly TextBox _markLayer;
    private readonly ComboBox _orientation;
    private readonly ComboBox _geometryStyle;
    private readonly CheckBox _partsAsBlocks;
    private readonly CheckBox _nestsAsBlocks;
    private readonly CheckBox _removeCommonEdges;
    private readonly CheckBox _showPreview;
    private readonly CheckBox _allMaterials = new() { Content = "Tất cả vật liệu · mỗi vật liệu một DXF", Margin = new Thickness(4, 3, 4, 3) };
    private int _sheetIndex;

    public DxfExportOptions? Options { get; private set; }
    public NestingSheetGroup? SelectedGroup => _materialGroup.SelectedItem as NestingSheetGroup;
    public bool AllMaterials => _allMaterials.IsChecked == true;
    private bool CombinedPreview => AllMaterials || SelectedValue<DxfFileLayout>(_layout) == DxfFileLayout.SingleFile;

    public DxfExportDialog(IReadOnlyList<NestingSheetGroup> groups, NestingSheetGroup? selectedGroup)
    {
        UiMotion.AnimateDialog(this);
        FontFamily = ThemePalette.AppFontFamily;
        Title = "Xuất Nest — DXF";
        Width = 1400; Height = 900; MinWidth = 1180; MinHeight = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemePalette.Brush("BgBrush", "#F3F6F9");
        ResizeMode = ResizeMode.CanResize;

        var root = new Grid { Margin = new Thickness(12) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var optionsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var optionsPanel = new StackPanel { Margin = new Thickness(0, 0, 3, 0) };
        _materialGroup = new ComboBox
        {
            ItemsSource = groups,
            DisplayMemberPath = nameof(NestingSheetGroup.Label),
            SelectedItem = selectedGroup,
            MinWidth = 250,
            Margin = new Thickness(4, 3, 4, 5)
        };
        _materialGroup.SelectionChanged += (_, _) =>
        {
            RefreshPreviewPatterns();
            RefreshTitle();
        };
        optionsPanel.Children.Add(Group("Vật liệu · độ dày", _allMaterials, _materialGroup));

        _partLayer = TextBox("Cut");
        _markLayer = TextBox("Mark");
        _orientation = Combo(new[] { ("0°", 0), ("90°", 90), ("180°", 180), ("270°", 270) });
        optionsPanel.Children.Add(Group("Layer gia công",
            FieldRow("Layer cắt (Cut)", _partLayer), FieldRow("Layer khắc dấu (Mark)", _markLayer),
            FieldRow("Hướng xoay bản vẽ", _orientation)));

        _layout = Combo(new[] { ("Riêng từng mẫu tấm", DxfFileLayout.MultipleFiles), ("Gộp vào một DXF", DxfFileLayout.SingleFile) });
        _version = Combo(new[]
        {
            ("AutoCAD R12", DxfTargetVersion.R12),
            ("AutoCAD 2000", DxfTargetVersion.AutoCAD2000),
            ("AutoCAD 2007", DxfTargetVersion.AutoCAD2007),
            ("AutoCAD 2010", DxfTargetVersion.AutoCAD2010),
            ("AutoCAD 2018", DxfTargetVersion.AutoCAD2018)
        });
        optionsPanel.Children.Add(Group("Tệp xuất (mm)", FieldRow("Cách xuất", _layout), FieldRow("Phiên bản DXF", _version)));

        _geometryStyle = Combo(new[]
        {
            ("Đường thẳng / cung (cơ bản)", DxfGeometryStyle.BasicLinesArcs),
            ("Đường Polyline xấp xỉ", DxfGeometryStyle.PolylineApproximation)
        });
        _partsAsBlocks = new CheckBox { Content = "Xuất Part dạng Block", Margin = new Thickness(4, 3, 4, 3) };
        _nestsAsBlocks = new CheckBox { Content = "Xuất Nest dạng Block", Margin = new Thickness(4, 3, 4, 3) };
        _removeCommonEdges = new CheckBox { Content = "Xóa cạnh chung", IsChecked = true, Margin = new Thickness(4, 3, 4, 3) };
        void UpdateCompatibilityOptions()
        {
            _partsAsBlocks.IsEnabled = _removeCommonEdges.IsChecked != true;
            _removeCommonEdges.IsEnabled = _partsAsBlocks.IsChecked != true;
        }
        _partsAsBlocks.Checked += (_, _) =>
        {
            _removeCommonEdges.IsChecked = false;
            UpdateCompatibilityOptions();
        };
        _partsAsBlocks.Unchecked += (_, _) => UpdateCompatibilityOptions();
        _removeCommonEdges.Checked += (_, _) =>
        {
            _partsAsBlocks.IsChecked = false;
            UpdateCompatibilityOptions();
        };
        _removeCommonEdges.Unchecked += (_, _) => UpdateCompatibilityOptions();
        UpdateCompatibilityOptions();
        optionsPanel.Children.Add(Group("Tùy chọn tương thích", FieldRow("Kiểu hình học", _geometryStyle), _partsAsBlocks, _nestsAsBlocks, _removeCommonEdges));

        optionsScroll.Content = optionsPanel;
        root.Children.Add(optionsScroll);

        var previewGrid = new Grid();
        Grid.SetColumn(previewGrid, 2);
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var previewHeading = new TextBlock { Text = "Xem trước", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = ThemePalette.Brush("TextPrimaryBrush", "#23364F"), Margin = new Thickness(0, 2, 0, 8) };
        previewGrid.Children.Add(previewHeading);
        var previewFrame = new Border { Background = ThemePalette.Brush("CardBgBrush", Colors.White), BorderBrush = ThemePalette.Brush("AppBorderBrush", "#CFD8E2"), BorderThickness = new Thickness(1), Padding = new Thickness(10), CornerRadius = new CornerRadius(5) };
        Grid.SetRow(previewFrame, 1);
        var previewBox = new Viewbox { Stretch = Stretch.Uniform, Child = _preview = new SheetThumbnailView { Width = 820, Height = 560, IsHitTestVisible = false } };
        var views = new Grid();
        _combinedScroll.Content = _combinedStrip;
        views.Children.Add(previewBox);
        views.Children.Add(_combinedScroll);
        previewFrame.Child = views;
        void UpdateLayoutPreview()
        {
            bool combined = CombinedPreview;
            _layout.IsEnabled = !AllMaterials;
            previewHeading.Text = AllMaterials ? "Xem trước · chọn vật liệu bên trái" : "Xem trước";
            _combinedScroll.Visibility = combined ? Visibility.Visible : Visibility.Collapsed;
            previewBox.Visibility = combined ? Visibility.Collapsed : Visibility.Visible;
            RefreshPreviewPatterns();
            RefreshTitle();
        }
        _layout.SelectionChanged += (_, _) => UpdateLayoutPreview();
        _orientation.SelectionChanged += (_, _) => UpdateLayoutPreview();
        _allMaterials.Checked += (_, _) => UpdateLayoutPreview();
        _allMaterials.Unchecked += (_, _) => UpdateLayoutPreview();
        previewGrid.Children.Add(previewFrame);
        var previewFooter = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        previewFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        previewFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _showPreview = new CheckBox { Content = "Hiện xem trước", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        _showPreview.Checked += (_, _) => previewFrame.Visibility = Visibility.Visible;
        _showPreview.Unchecked += (_, _) => previewFrame.Visibility = Visibility.Collapsed;
        Grid.SetRow(previewFooter, 2);
        previewFooter.Children.Add(_showPreview);
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var prev = Button("‹", false); prev.Width = 34; prev.ToolTip = "Tấm trước"; prev.Click += (_, _) => SetSheet(_sheetIndex - 1);
        _pageCount = new TextBlock { Text = "1 / 1", Width = 190, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = ThemePalette.Brush("TextSecondaryBrush", Colors.DimGray) };
        var next = Button("›", false); next.Width = 34; next.ToolTip = "Tấm tiếp theo"; next.Click += (_, _) => SetSheet(_sheetIndex + 1);
        navigation.Children.Add(prev); navigation.Children.Add(_pageCount); navigation.Children.Add(next);
        Grid.SetColumn(navigation, 2); previewFooter.Children.Add(navigation);
        previewGrid.Children.Add(previewFooter);
        root.Children.Add(previewGrid);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var cancel = Button("Hủy", false); cancel.IsCancel = true;
        var export = Button("Xuất", true); export.IsDefault = true; export.Click += Export_Click;
        footer.Children.Add(export); footer.Children.Add(cancel);
        Grid.SetColumnSpan(footer, 3);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (System.Windows.Input.Key.PageUp or System.Windows.Input.Key.PageDown)) return;
            SetSheet(_sheetIndex + (e.Key == System.Windows.Input.Key.PageUp ? -1 : 1));
            e.Handled = true;
        };
        UpdateLayoutPreview();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        string cutLayer = _partLayer.Text.Trim();
        string markLayer = _markLayer.Text.Trim();
        if (!DxfExportOptions.AreProductionLayerNamesValid(cutLayer, markLayer))
        {
            ConfirmationDialog.Warn(this, "Tên layer không hợp lệ",
                "Nhập hai tên layer khác nhau, từ 1 đến 31 ký tự. Tránh ký tự dành riêng của DXF và tên 0.");
            return;
        }
        Options = new DxfExportOptions
        {
            ProductionLayers = true,
            PartLayerName = cutLayer,
            MarkLayerName = markLayer,
            NestOrientation = SelectedValue<int>(_orientation),
            FileLayout = SelectedValue<DxfFileLayout>(_layout),
            GeometryStyle = SelectedValue<DxfGeometryStyle>(_geometryStyle),
            ExportPartsAsBlocks = _partsAsBlocks.IsChecked == true,
            ExportNestsAsBlocks = _nestsAsBlocks.IsChecked == true,
            RemoveCommonEdges = _removeCommonEdges.IsChecked == true,
            Units = DxfOutputUnits.Millimeters,
            TargetVersion = SelectedValue<DxfTargetVersion>(_version)
        };
        DialogResult = true;
    }

    private void SetSheet(int index)
    {
        if (_patterns.Count == 0) return;
        _sheetIndex = Math.Clamp(index, 0, _patterns.Count - 1);
        _preview.Sheet = _patterns[_sheetIndex].Sheet;
        if (_combinedScroll.IsVisible && _combinedStrip.Children.Count > _sheetIndex)
            ((FrameworkElement)_combinedStrip.Children[_sheetIndex]).BringIntoView();
        _pageCount.Text = $"{_sheetIndex + 1} / {_patterns.Count} mẫu · {_patterns[_sheetIndex].Quantity} tấm";
    }

    private void RefreshTitle()
    {
        Title = AllMaterials ? "Xuất DXF · Tất cả vật liệu" : SelectedGroup is { } group
            ? $"Xuất DXF · {group.Material} · {group.Thickness:0.###} mm" : "Xuất DXF";
    }

    private void RefreshPreviewPatterns()
    {
        var group = SelectedGroup;
        _patterns = AllMaterials && group != null
            ? _materialGroup.Items.OfType<NestingSheetGroup>()
                .Where(item => string.Equals(item.Material.Trim(), group.Material.Trim(), StringComparison.OrdinalIgnoreCase))
                .SelectMany(item => item.Patterns).ToArray()
            : group?.Patterns ?? Array.Empty<NestingPatternItem>();
        _combinedStrip.Children.Clear();
        int rotation = SelectedValue<int>(_orientation);
        _preview.LayoutTransform = new RotateTransform(rotation);
        if (CombinedPreview && _patterns.Count > 0)
        {
            double maxHeight = _patterns.Max(p => rotation % 180 == 0 ? p.Sheet.Height : p.Sheet.Width);
            double scale = 180 / maxHeight;
            foreach (var pattern in _patterns)
            {
                var card = new StackPanel { Margin = new Thickness(0, 0, 500 * scale, 0), VerticalAlignment = VerticalAlignment.Bottom };
                card.Children.Add(new TextBlock { Text = $"{pattern.Name}   SL {pattern.Quantity}", Foreground = ThemePalette.Brush("TextPrimaryBrush", Colors.Black) });
                card.Children.Add(new SheetThumbnailView { Sheet = pattern.Sheet, Width = scale * pattern.Sheet.Width,
                    Height = scale * pattern.Sheet.Height, LayoutTransform = new RotateTransform(rotation) });
                _combinedStrip.Children.Add(card);
            }
        }
        _sheetIndex = 0;
        if (_patterns.Count > 0) SetSheet(0);
        else
        {
            _preview.Sheet = null;
            _pageCount.Text = "0 / 0 mẫu";
        }
    }

    private static GroupBox Group(string title, params UIElement[] controls)
    {
        var panel = new StackPanel { Margin = new Thickness(5, 1, 5, 4) };
        foreach (var control in controls) panel.Children.Add(control);
        return new GroupBox { Header = title, Content = panel, Margin = new Thickness(0, 0, 0, 7), Padding = new Thickness(6, 4, 6, 5), Foreground = ThemePalette.Brush("TextPrimaryBrush", "#344257"), FontSize = 11 };
    }

    private static Grid FieldRow(string label, FrameworkElement control)
    {
        var grid = new Grid { Margin = new Thickness(3, 3, 3, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(176) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = ThemePalette.Brush("TextSecondaryBrush", "#56677A"), FontSize = 10 };
        Grid.SetColumn(control, 1); grid.Children.Add(text); grid.Children.Add(control);
        return grid;
    }

    private static TextBox TextBox(string value) => new() { Text = value, Padding = new Thickness(5, 3, 5, 3), BorderBrush = ThemePalette.Brush("AppBorderBrush", "#D5DEE7"), Background = ThemePalette.Brush("FieldBgBrush", Colors.White), FontSize = 11 };

    private static ComboBox Combo<T>(IEnumerable<(string Text, T Value)> values)
    {
        var combo = new ComboBox
        {
            MinWidth = 120,
            Padding = new Thickness(4, 2, 4, 2),
            FontSize = 10,
            SelectedValuePath = nameof(ComboBoxItem.Tag)
        };
        foreach (var value in values)
            combo.Items.Add(new ComboBoxItem { Content = value.Text, Tag = value.Value });
        combo.SelectedIndex = 0;
        return combo;
    }

    private static T SelectedValue<T>(ComboBox combo) => combo.SelectedValue is T value ? value : default!;

    private static Button Button(string text, bool primary) => new()
    {
        Content = text,
        Padding = new Thickness(13, 6, 13, 6),
        Margin = new Thickness(4, 0, 4, 0),
        FontSize = 11,
        Background = primary ? ThemePalette.Brush("PrimaryBrush", "#11A7A1") : ThemePalette.Brush("SurfaceBrush", Colors.White),
        Foreground = primary ? ThemePalette.Brush("OnPrimaryBrush", Colors.White) : ThemePalette.Brush("TextPrimaryBrush", "#344257"),
        BorderBrush = primary ? ThemePalette.Brush("PrimaryBrush", "#11A7A1") : ThemePalette.Brush("AppBorderBrush", "#DCE4EB"),
        BorderThickness = new Thickness(1),
        Cursor = System.Windows.Input.Cursors.Hand
    };

    private static SolidColorBrush Brush(string value) => new((Color)ColorConverter.ConvertFromString(value));
}
