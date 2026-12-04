using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private ProjectWelcomeWindow? _welcomeWindow;
    private bool _startupProjectReady;
    private readonly DispatcherTimer _headerClock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly ObservableCollection<SheetPresetRow> _sheetPresetRows = new();
    private bool _updatingZoomPreset;
    private bool _syncingSheetPresetRows;
    private bool _sheetPresetRowsSyncQueued;
    private System.Windows.Point _nestingPartDragStart;
    private PartItem? _nestingPartDragCandidate;
    private PartItem? _dropPreviewValidatedPart;
    private System.Windows.Point _lastDropPreviewValidatedCenter;
    private string? _dropPreviewValidationError;
    private long _lastDropPreviewValidationTick;
    private bool _isDarkTheme;
    private ResourceDictionary? _darkThemeDict;
    private PartGridAlignmentSettings _partGridAlignmentSettings = new();
    private sealed record PartGridAlignmentChoice(DataGridColumn Column, bool IsHeader, PartGridTextAlignment Alignment);

    private bool _importingDrawing;

    private async void ImportCombinedDxf(object sender, RoutedEventArgs e)
    {
        if (_importingDrawing || !_vm.IsIdle) return;
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "Chọn bản vẽ DXF tổng", Filter = "DXF (*.dxf)|*.dxf" };
        if (ShowWithDimmedBackground(RootLayout, () => picker.ShowDialog(this)) != true) return;
        try
        {
            string path = picker.FileName;
            Core.CombinedDrawing drawing;
            var previousCursor = Cursor;
            RootLayout.IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            try { drawing = await Task.Run(() => Core.CombinedDrawing.Read(path)); }
            finally
            {
                Cursor = previousCursor;
                RootLayout.IsEnabled = true;
            }
            if (!IsVisible) return;
            var review = new CombinedDrawingWindow(drawing) { Owner = this };
            if (ShowWithDimmedBackground(RootLayout, review.ShowDialog) != true) return;
            _importingDrawing = true;
            RootLayout.IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            try { await _vm.ImportCombinedDrawingAsync(drawing); }
            finally
            {
                _importingDrawing = false;
                RootLayout.IsEnabled = true;
                Cursor = previousCursor;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            new WpfDialogService(this).ShowMessage($"Không thể nhập DXF tổng.\n\n{ex.Message}");
        }
    }

    public MainWindow(NestSettings settings, ProjectHistory? projectHistory = null)
    {
        InitializeComponent();
        System.Windows.Data.Binding.AddSourceUpdatedHandler(this, PartEdit_SourceUpdated);
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height));
        UpdateHeaderLayout(ActualWidth);
        LoadThemePreference();
        _vm = new MainViewModel(new WpfDialogService(() => (Window?)_welcomeWindow ?? this), settings, projectHistory);
        _vm.Toasts.LoadHistory(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(ProjectHistory.DefaultFilePath)!, "notification-history.json"));
        DataContext = _vm;
        NoticePanel.DataContext = _vm;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Presets))
                ScheduleSheetPresetRowsSync();
        };
        LoadPartGridAlignmentSettings();
        ApplyPartGridAlignmentSettings();
        PartsGrid.AddHandler(FrameworkElement.ContextMenuOpeningEvent,
            new ContextMenuEventHandler(PartColumnContextMenu_Opening), true);
        SheetPresetsGrid.ItemsSource = _sheetPresetRows;
        _vm.Presets.CollectionChanged += (_, _) => ScheduleSheetPresetRowsSync();
        SyncSheetPresetRows();
        var assembly = typeof(MainWindow).Assembly;
        var version = assembly.GetName().Version;
        var releaseDate = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ReleaseDate").Value;
        AboutVersion.Text = $"Phiên bản {version?.ToString(3)} · Cập nhật {releaseDate}";
        _vm.Parts.CollectionChanged += (_, _) =>
        {
            UpdatePartSelectionSummary();
        };
        SheetCanvas.ZoomChanged += SheetCanvas_ZoomChanged;
        SheetCanvas.DragOver += SheetCanvas_DragOver;
        SheetCanvas.DragLeave += SheetCanvas_DragLeave;
        SheetCanvas.SelectionChanged += SheetCanvas_SelectionChanged;
        SheetCanvas.DeleteSelectedPlacementsRequested += SheetCanvas_DeleteSelectedPlacementsRequested;
        UpdatePartSelectionSummary();
        UpdateZoomReadout();
        MainTabs.SelectionChanged += MainTabs_SelectionChanged;
        SyncRail();
        UpdateWindowStateVisuals();
        UpdateHeaderClock();
        _headerClock.Tick += (_, _) => UpdateHeaderClock();
        Closed += (_, _) => _headerClock.Stop();
        _headerClock.Start();
    }

    private void RemoveRecent_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is RecentProject project) _vm.RemoveRecentProject(project);
    }
    private void ClearRecent_Click(object sender, RoutedEventArgs e) => _vm.RemoveRecentProject(null);
    private void Bell_Click(object sender, RoutedEventArgs e) => NoticePopup.IsOpen = !NoticePopup.IsOpen;
    private void ReadNotice_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is Notice notice) _vm.Toasts.MarkRead(notice);
    }
    private void ReadAll_Click(object sender, RoutedEventArgs e) => _vm.Toasts.MarkRead();
    private void ClearNotices_Click(object sender, RoutedEventArgs e)
    {
        NoticePopup.IsOpen = false;
        if (ConfirmationDialog.Confirm(this, "Lịch sử thông báo", "Xóa tất cả thông báo đã lưu?", "Xóa"))
            _vm.Toasts.ClearHistory();
    }

    private void UpdateHeaderClock()
    {
        var now = DateTime.Now;
        ClockPulse.Opacity = now.Second % 2 == 0 ? 1 : 0.45;
        HeaderTime.Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        HeaderDate.Text = now.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    private void SyncRail()
    {
        var rail = new[] { NavFile, NavPart, NavSheets, NavNesting, NavSetup, NavInfo };
        int i = MainTabs.SelectedIndex;
        if (i >= 0 && i < rail.Length && rail[i].IsChecked != true) rail[i].IsChecked = true;
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MainTabs)) return;
        SyncRail();
    }

    private void Toast_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement toast) UiMotion.ToastLoaded(toast);
    }

    private void SheetCanvas_ZoomChanged(object? sender, EventArgs e) => UpdateZoomReadout();

    private void UpdateZoomReadout()
    {
        double percent = SheetCanvas.ZoomPercent;
        string text = $"{percent:0}%";
        _updatingZoomPreset = true;
        var match = ZoomPresetBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item =>
            double.TryParse(item.Tag?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out double value) &&
            Math.Abs(value - percent) < 0.5);
        ZoomPresetBox.SelectedItem = match;
        ZoomPresetBox.Text = text;
        _updatingZoomPreset = false;
    }

    private void ZoomPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingZoomPreset || SheetCanvas == null || ZoomPresetBox.SelectedItem is not ComboBoxItem item) return;
        string? tag = item.Tag?.ToString();
        if (tag == "Fit") SheetCanvas.ZoomToFit();
        else if (double.TryParse(tag, NumberStyles.Number, CultureInfo.InvariantCulture, out double percent))
            SheetCanvas.SetZoomPercent(percent);
    }

    private void TabNav_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsIdle)
        {
            SyncRail();
            return;
        }
        if (sender is FrameworkElement { Tag: not null } element && int.TryParse(element.Tag.ToString(), out int index))
            MainTabs.SelectedIndex = index;
    }

    internal bool OpenStartupProject(string[] paths)
    {
        var project = FindProjectPath(paths);
        if (project != null && _vm.OpenProject(project))
        {
            _startupProjectReady = true;
            return true;
        }

        var welcome = new ProjectWelcomeWindow(_vm.OpenProjectDialog, _vm.CreateNewProjectFromDialog) { Owner = this };
        _welcomeWindow = welcome;
        try
        {
            if (ShowWithDimmedBackground(RootLayout, welcome.ShowDialog) != true) return false;
        }
        finally { _welcomeWindow = null; }
        _startupProjectReady = true;
        if (project == null && paths.Length > 0) _ = _vm.AddPathsAsync(paths);
        return true;
    }

    internal static bool? ShowWithDimmedBackground(UIElement background, Func<bool?> showDialog)
    {
        var previousEffect = background.Effect;
        double previousOpacity = background.Opacity;
        try
        {
            background.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 8 };
            background.Opacity = previousOpacity * 0.62;
            return showDialog();
        }
        finally
        {
            background.Effect = previousEffect;
            background.Opacity = previousOpacity;
        }
    }

    private void OpenProjectGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ProjectGroupItem group }) return;
        _vm.SelectedProjectGroup = group;
        MainTabs.SelectedIndex = group.Metrics is { } metrics && metrics.Placed >= metrics.Requested && metrics.Requested > 0 ? 3 : 1;
    }

    private void ProjectGroupsList_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(ProjectGroupsList, source) is not ListBoxItem row)
            return;
        row.IsSelected = true;
    }

    private void CreateProjectGroup_Click(object sender, RoutedEventArgs e)
    {
        string? name = PromptForText("Tạo nhóm vật liệu", "Tên nhóm mới", "", "Tạo nhóm");
        if (name == null) return;
        if (string.IsNullOrWhiteSpace(name))
        {
            _vm.Toasts.Show(ToastKind.Warning, "Tên nhóm chưa hợp lệ", "Hãy nhập tên cho nhóm vật liệu.");
            return;
        }
        _vm.CreateProjectGroup(name);
    }

    private void RenameProjectGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = _vm.SelectedProjectGroup;
        if (group == null) return;
        string? name = PromptForText("Đổi tên nhóm vật liệu", "Tên nhóm", group.Name, "Lưu");
        if (name == null) return;
        if (string.IsNullOrWhiteSpace(name))
        {
            _vm.Toasts.Show(ToastKind.Warning, "Tên nhóm chưa hợp lệ", "Hãy nhập tên cho nhóm vật liệu.");
            return;
        }
        _vm.RenameProjectGroup(group, name);
    }

    private void ProjectGroupsContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var removeItem = menu.Items.OfType<MenuItem>().FirstOrDefault(item =>
            string.Equals(item.Header?.ToString(), "Gỡ nhóm khỏi dự án", StringComparison.Ordinal));
        if (removeItem != null) removeItem.IsEnabled = _vm.ProjectGroups.Count > 1;
    }

    private void RemoveProjectGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = _vm.SelectedProjectGroup;
        if (group == null || _vm.ProjectGroups.Count <= 1) return;
        if (ConfirmationDialog.Confirm(this, "Gỡ nhóm vật liệu",
                $"Gỡ nhóm “{group.Name}” khỏi dự án? Tệp workspace vẫn được giữ lại.", "Gỡ nhóm"))
            _vm.RemoveProjectGroupCommand.Execute(null);
    }

    private string? PromptForText(string title, string label, string initialText, string confirmText)
    {
        var dialog = new Window
        {
            Title = title,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            FontFamily = ThemePalette.AppFontFamily,
            Foreground = (Brush)FindResource("TextPrimaryBrush"),
            ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height,
            Width = 420
        };
        UiMotion.AnimateDialog(dialog);
        var surface = new Border
        {
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20)
        };
        surface.SetResourceReference(Border.BackgroundProperty, "CardBgBrush");
        surface.SetResourceReference(Border.BorderBrushProperty, "AppBorderBrush");
        surface.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 20,
            ShadowDepth = 4,
            Opacity = 0.2,
            Color = System.Windows.Media.Colors.Black
        };
        surface.Child = new StackPanel();
        var content = (StackPanel)surface.Child;
        content.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 14)
        });
        content.Children.Add(new TextBlock
        {
            Text = label,
            Margin = new Thickness(0, 0, 0, 5)
        });
        var input = new TextBox
        {
            Text = initialText,
            MinWidth = 360,
            Margin = new Thickness(0, 0, 0, 18)
        };
        input.SetResourceReference(FrameworkElement.StyleProperty, "Field");
        content.Children.Add(input);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancel = new Button
        {
            Content = "Hủy",
            IsCancel = true,
            MinWidth = 84,
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(14, 8, 14, 8)
        };
        cancel.SetResourceReference(FrameworkElement.StyleProperty, "BaseButton");
        var confirm = new Button
        {
            Content = confirmText,
            IsDefault = true,
            MinWidth = 100,
            Padding = new Thickness(14, 8, 14, 8)
        };
        confirm.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        confirm.Click += (_, _) => dialog.DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        content.Children.Add(buttons);
        dialog.Content = surface;
        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private void OpenStandardShapeLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new StandardShapeLibraryWindow(this);
        if (dialog.ShowDialog() == true)
            _vm.AddTemplate(dialog.Shape, dialog.ShapeWidth, dialog.ShapeHeight, dialog.Sides);
    }

    private void OpenPartPreview_Click(object sender, RoutedEventArgs e)
    {
        var part = _vm.SelectedPart;
        if (part == null) return;
        var preview = new PartPreviewView
        {
            Part = part,
            Focusable = true
        };
        var background = new Border
        {
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 12, 0, 14),
            Child = preview
        };
        background.SetResourceReference(Border.BackgroundProperty, "ThumbBgBrush");
        background.SetResourceReference(Border.BorderBrushProperty, "AppBorderBrush");
        var dialog = new Window
        {
            Title = $"Xem trước chi tiết — {part.Name}",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 1180,
            Height = 820,
            MinWidth = 1000,
            MinHeight = 700,
            Background = (Brush)FindResource("BgBrush"),
            FontFamily = FontFamily,
            FontSize = FontSize
        };
        UiMotion.AnimateDialog(dialog);
        var panel = new Grid { Margin = new Thickness(18) };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var title = new TextBlock
        {
            Text = $"{part.Name}  ·  {part.Width:0.##} × {part.Height:0.##} mm",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(title, 0);
        panel.Children.Add(title);
        Grid.SetRow(background, 1);
        panel.Children.Add(background);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var zoomOut = new Button { Content = "−", MinWidth = 40, ToolTip = "Thu nhỏ" };
        zoomOut.SetResourceReference(FrameworkElement.StyleProperty, "BaseButton");
        zoomOut.Click += (_, _) => preview.ZoomBy(1 / 1.2);
        var zoomIn = new Button { Content = "+", MinWidth = 40, ToolTip = "Phóng to" };
        zoomIn.SetResourceReference(FrameworkElement.StyleProperty, "BaseButton");
        zoomIn.Click += (_, _) => preview.ZoomBy(1.2);
        var fit = new Button { Content = "Vừa khung", Margin = new Thickness(8, 0, 8, 0) };
        fit.SetResourceReference(FrameworkElement.StyleProperty, "BaseButton");
        fit.Click += (_, _) => preview.ZoomToFit();
        var close = new Button { Content = "Đóng", MinWidth = 90, IsDefault = true };
        close.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        close.Click += (_, _) => dialog.Close();
        controls.Children.Add(zoomOut);
        controls.Children.Add(zoomIn);
        controls.Children.Add(fit);
        controls.Children.Add(close);
        Grid.SetRow(controls, 2);
        panel.Children.Add(controls);
        dialog.Content = panel;
        dialog.ShowDialog();
    }

    private void SheetCanvas_DeleteSelectedPlacementsRequested(object? sender, EventArgs e)
    {
        int count = SheetCanvas.SelectedIndices.Count;
        if (count == 0) return;
        if (!ConfirmationDialog.Confirm(this, "Xóa chi tiết trên tấm",
                $"Xóa {count} chi tiết đang chọn khỏi tấm? Danh sách Part vẫn được giữ lại.", "Xóa"))
            return;
        _vm.DeleteSelectedPlacements();
        SheetCanvas.ClearSelection();
    }

    private void DeleteSelectedSheet_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedSheet == null) return;
        var pattern = _vm.SelectedNestingPattern;
        string target = pattern?.Name ?? $"Tấm {_vm.SelectedSheet.Sheet.Index}";
        string scope = pattern?.Quantity > 1 ? " Chỉ xóa một tấm đại diện; số lượng mẫu sẽ được cập nhật." : "";
        if (ConfirmationDialog.Confirm(this, "Xóa nesting của tấm",
                $"Xóa nesting của {target}? Các chi tiết sẽ được giữ lại để xếp lại.{scope}", "Xóa nesting"))
            _vm.DeleteSelectedSheet();
    }

    private void WindowMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void WindowMaximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void WindowClose_Click(object sender, RoutedEventArgs e) => Close();

    private static string ThemeFile => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nesting2D", "theme.txt");

    private const string SettingsProfileFilter = "Cấu hình Cyclone Nest2D (*.json)|*.json";

    private void ExportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dialogs = new WpfDialogService(this);
        string? path = dialogs.PickSaveFile("Xuất cấu hình", SettingsProfileFilter, "CycloneNest2D-settings.json");
        if (path == null) return;
        try
        {
            var profile = new AppSettingsProfile(_vm.Settings, _isDarkTheme, _partGridAlignmentSettings, ReportPreviewPreferences.Load());
            profile.Export(path);
            _vm.Toasts.Show(ToastKind.Success, "Đã xuất cấu hình", System.IO.Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            dialogs.ShowMessage($"Không thể xuất cấu hình.\n\n{ex.Message}");
        }
    }

    private void ImportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dialogs = new WpfDialogService(this);
        string? path = dialogs.PickOpenFile("Nhập cấu hình", SettingsProfileFilter);
        if (path == null) return;
        try
        {
            var profile = AppSettingsProfile.Import(path);
            if (!dialogs.Confirm("Áp dụng cấu hình từ file và thay thế thiết lập hiện tại trên máy này?")) return;
            profile.SaveLocally(ThemeFile);
            _vm.ApplyImportedSettings(profile.Nesting);
            ApplyTheme(profile.DarkTheme);
            _partGridAlignmentSettings = profile.Columns;
            ApplyPartGridAlignmentSettings();
            _vm.Toasts.Show(ToastKind.Success, "Đã nhập cấu hình", System.IO.Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            System.Text.Json.JsonException or AggregateException)
        {
            dialogs.ShowMessage($"Không thể nhập cấu hình.\n\n{ex.Message}");
        }
    }

    private void LoadThemePreference()
    {
        bool dark = false;
        try
        {
            if (System.IO.File.Exists(ThemeFile))
            {
                string preference = System.IO.File.ReadAllText(ThemeFile).Trim();
                if (preference.Equals("dark", StringComparison.OrdinalIgnoreCase))
                    dark = true;
                else if (!preference.Equals("light", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Giá trị giao diện chỉ có thể là 'light' hoặc 'dark'.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ConfirmationDialog.Warn(this, "Không thể đọc thiết lập giao diện",
                $"Không thể đọc tùy chọn giao diện. Sẽ dùng giao diện sáng mặc định.\n\n{ex.Message}");
        }
        ApplyTheme(dark);
    }

    private void ApplyTheme(bool dark)
    {
        var merged = Application.Current.Resources.MergedDictionaries;
        _darkThemeDict ??= new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Themes/DesignSystem.Dark.xaml", UriKind.Absolute)
        };
        if (dark && !merged.Contains(_darkThemeDict)) merged.Add(_darkThemeDict);
        else if (!dark && merged.Contains(_darkThemeDict)) merged.Remove(_darkThemeDict);
        _isDarkTheme = dark;

        // Nút hiện biểu tượng của chế độ sẽ chuyển tới: đang tối -> mặt trời, đang sáng -> mặt trăng.
        if (ThemeIcon != null) ThemeIcon.Data = (Geometry)FindResource(dark ? "IcSun" : "IcMoon");
        if (ThemeButton != null) ThemeButton.ToolTip = dark ? "Chuyển sang giao diện sáng" : "Chuyển sang giao diện tối";

        // Các control tự vẽ (DrawingContext) không theo DynamicResource nên phải vẽ lại.
        SheetCanvas?.InvalidateVisual();
        PartPreview?.InvalidateVisual();
        InvalidateThumbnails(this);
    }

    private static void InvalidateThumbnails(DependencyObject root)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is SheetThumbnailView t) t.InvalidateVisual();
            else if (c is PartPreviewView p) p.InvalidateVisual();
            InvalidateThumbnails(c);
        }
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        ApplyTheme(!_isDarkTheme);
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ThemeFile)!);
            System.IO.File.WriteAllText(ThemeFile, _isDarkTheme ? "dark" : "light");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ConfirmationDialog.Warn(this, "Không thể lưu thiết lập giao diện",
                $"Không thể lưu tùy chọn giao diện. Giao diện hiện tại vẫn được áp dụng cho phiên này.\n\n{ex.Message}");
        }
    }

    private void ToggleShortcutOverlay_Click(object sender, RoutedEventArgs e) => ToggleShortcutOverlay();

    private void ToggleShortcutOverlay()
    {
        if (ShortcutOverlayPopup == null) return;
        if (ShortcutOverlayPopup.IsOpen)
        {
            ShortcutOverlayPopup.IsOpen = false;
            return;
        }

        ShortcutOverlayText.Text =
            "Ctrl+N — dự án mới\n" +
            "Ctrl+O — mở dự án\n" +
            "Ctrl+S — xác nhận lưu dự án\n" +
            "Ctrl+Z / Ctrl+Y — hoàn tác / làm lại chỉnh sửa Nesting\n" +
            "Ctrl+D — thêm DXF\n" +
            "F5 — nesting các dòng đã chọn\n" +
            "R — xoay chi tiết\n" +
            "M — lật chi tiết\n" +
            "Delete — xóa phần tử đang chọn\n" +
            "Esc — đóng màn hình trợ giúp";
        ShortcutOverlayPopup.IsOpen = true;
    }

    private void Window_StateChanged(object? sender, EventArgs e) => UpdateWindowStateVisuals();

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateHeaderLayout(e.NewSize.Width);

    private void UpdateHeaderLayout(double width)
    {
        if (BrandName == null) return;

        bool compact = width < 1280;
        BrandName.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ProjectGroupLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ProjectTitle.MaxWidth = compact ? 135 : 210;
        ProjectGroupCombo.Width = compact ? 160 : 210;
    }

    private void UpdateWindowStateVisuals()
    {
        bool max = WindowState == WindowState.Maximized;
        if (MaxGlyph != null) MaxGlyph.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        if (RestoreGlyph != null) RestoreGlyph.Visibility = max ? Visibility.Visible : Visibility.Collapsed;
        // Cửa sổ không viền khi phóng to bị tràn ra ngoài màn hình một đoạn bằng viền resize.
        if (RootLayout != null)
        {
            var t = SystemParameters.WindowResizeBorderThickness;
            double x = t.Left + SystemParameters.FixedFrameVerticalBorderWidth;
            double y = t.Top + SystemParameters.FixedFrameHorizontalBorderHeight;
            RootLayout.Margin = max ? new Thickness(x, y, x, y) : new Thickness(0);
        }
    }

    private PartItem[] _layerParts = [];
    private bool _refreshLayersPending;
    private void PartsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != PartsGrid) return;
        UpdatePartSelectionSummary();
        foreach (var part in _layerParts) part.Layers.CollectionChanged -= LayerListChanged;
        _layerParts = PartsGrid.SelectedItems.OfType<PartItem>().Where(p => p.IsDxf).ToArray();
        foreach (var part in _layerParts) part.Layers.CollectionChanged += LayerListChanged;
        RefreshLayerList();
    }

    private void LayerListChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_refreshLayersPending) return;
        _refreshLayersPending = true;
        Dispatcher.BeginInvoke(new Action(() => { _refreshLayersPending = false; RefreshLayerList(); }));
    }

    private void RefreshLayerList()
    {
        if (LayerList == null) return;
        LayerHeading.Text = _layerParts.Length > 1 ? $"Layer DXF · {_layerParts.Length} chi tiết" : "Layer DXF";
        LayerList.ItemsSource = _layerParts.Length == 1 ? _layerParts[0].Layers :
            _layerParts.SelectMany(p => p.Layers).GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select((g, i) => new SelectedLayer(i + 1, g.Key, g.ToArray())).ToArray();
    }

    private void LoadPartGridAlignmentSettings()
    {
        try
        {
            _partGridAlignmentSettings = PartGridAlignmentSettings.Load(PartGridAlignmentSettings.DefaultFilePath);
        }
        catch (Exception ex)
        {
            ConfirmationDialog.Warn(this, "Lỗi thiết lập giao diện",
                $"Không thể đọc tùy chọn căn chỉnh cột.\n\n{ex.Message}\n\nSẽ dùng căn giữa mặc định.");
            _partGridAlignmentSettings = new PartGridAlignmentSettings();
        }
    }

    private void ApplyPartGridAlignmentSettings()
    {
        foreach (var column in PartsGrid.Columns)
        {
            string name = column.Header?.ToString() ?? "";
            var alignment = _partGridAlignmentSettings.Get(name);
            var horizontal = PartGridAlignmentSettings.ToHorizontalAlignment(alignment.Content);

            var cellStyle = new Style(typeof(DataGridCell), (Style)FindResource("ModernTableCell"));
            var invalid = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(PartItem.HasDxfError)), Value = true };
            invalid.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("DangerBtnBgBrush")));
            invalid.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("DangerTextBrush")));
            cellStyle.Triggers.Add(invalid);
            var selectedError = new MultiDataTrigger();
            selectedError.Conditions.Add(new Condition(new System.Windows.Data.Binding(nameof(PartItem.HasDxfError)), true));
            selectedError.Conditions.Add(new Condition(new System.Windows.Data.Binding(nameof(DataGridCell.IsSelected))
                { RelativeSource = System.Windows.Data.RelativeSource.Self }, true));
            selectedError.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension("SelectedErrorBgBrush")));
            selectedError.Setters.Add(new Setter(BorderBrushProperty, new DynamicResourceExtension("PartSelectionBorderBrush")));
            selectedError.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(name == "STT" ? 3 : 0, 0, 0, 0)));
            cellStyle.Triggers.Add(selectedError);
            cellStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, horizontal));
            cellStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            cellStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("PartListBorderBrush")));
            cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            column.CellStyle = cellStyle;

            var headerStyle = new Style(typeof(DataGridColumnHeader), (Style)FindResource("PartTableHeader"));
            headerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,
                PartGridAlignmentSettings.ToHorizontalAlignment(alignment.Header)));
            column.HeaderStyle = headerStyle;

            if (column is not DataGridTextColumn textColumn) continue;

            string elementStyleKey = textColumn switch
            {
                PartNameColumn => "PartNameText",
                _ when name == "Thông tin / ghi chú" => "PartImportInfoText",
                _ => "CenteredText"
            };
            var elementStyle = new Style(typeof(TextBlock), (Style)FindResource(elementStyleKey));
            elementStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,
                PartGridAlignmentSettings.ToTextAlignment(alignment.Content)));
            textColumn.ElementStyle = elementStyle;

            var editStyle = new Style(typeof(TextBox), (Style)FindResource("CenteredEditor"));
            editStyle.Setters.Add(new Setter(TextBox.TextAlignmentProperty,
                PartGridAlignmentSettings.ToTextAlignment(alignment.Content)));
            editStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, horizontal));
            textColumn.EditingElementStyle = editStyle;
        }
    }

    private void PartColumnContextMenu_Opening(object sender, ContextMenuEventArgs e)
    {
        DependencyObject? source = e.OriginalSource as DependencyObject;
        while (source != null && source is not DataGridColumnHeader)
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        if (source is not DataGridColumnHeader header) return;

        string columnName = header.Column.Header?.ToString() ?? "";
        var alignment = _partGridAlignmentSettings.Get(columnName);
        var menu = CreatePartColumnAlignmentMenu(header.Column, alignment);
        header.ContextMenu = menu;
        menu.PlacementTarget = header;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private ContextMenu CreatePartColumnAlignmentMenu(DataGridColumn column, PartGridColumnAlignment alignment)
    {
        var menu = new ContextMenu();
        AddAlignmentGroup(menu, column, "Căn tiêu đề", isHeader: true, selected: alignment.Header);
        AddAlignmentGroup(menu, column, "Căn nội dung", isHeader: false, selected: alignment.Content);
        return menu;
    }

    private void AddAlignmentGroup(ContextMenu menu, DataGridColumn column, string label, bool isHeader, PartGridTextAlignment selected)
    {
        var group = new MenuItem { Header = label };
        foreach (var value in new[] { PartGridTextAlignment.Left, PartGridTextAlignment.Center })
        {
            group.Items.Add(new MenuItem
            {
                Header = value == PartGridTextAlignment.Left ? "Căn trái" : "Căn giữa",
                Tag = new PartGridAlignmentChoice(column, isHeader, value),
                IsCheckable = true,
                IsChecked = value == selected
            });
        }
        foreach (var option in group.Items.OfType<MenuItem>())
            option.Click += PartColumnAlignment_Click;
        menu.Items.Add(group);
    }

    private void PartColumnAlignment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: PartGridAlignmentChoice choice }) return;
        string columnName = choice.Column.Header?.ToString() ?? "";
        var alignment = _partGridAlignmentSettings.Get(columnName);
        if (choice.IsHeader) alignment.Header = choice.Alignment;
        else alignment.Content = choice.Alignment;
        _partGridAlignmentSettings.Set(columnName, alignment);
        ApplyPartGridAlignmentSettings();
        if (sender is MenuItem option &&
            ItemsControl.ItemsControlFromItemContainer(option) is MenuItem group &&
            ItemsControl.ItemsControlFromItemContainer(group) is ContextMenu menu)
            menu.IsOpen = false;
        try
        {
            _partGridAlignmentSettings.Save(PartGridAlignmentSettings.DefaultFilePath);
        }
        catch (Exception ex)
        {
            ConfirmationDialog.Warn(this, "Lỗi lưu thiết lập giao diện",
                $"Không thể lưu tùy chọn căn chỉnh cột.\n\n{ex.Message}");
        }
    }

    private void OpenCommandMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void UpdatePartSelectionSummary()
    {
        if (PartSelectionSummary == null || PartsGrid == null) return;
        int total = _vm.Parts.Count;
        int selected = PartsGrid.SelectedItems.Count;
        PartSelectionSummary.Text = selected == 0 ? $"{total} dòng" : $"Đã chọn {selected} dòng";
        ClearSelectionButton.Visibility = DeleteSelectedPartsButton.Visibility = selected > 0 ? Visibility.Visible : Visibility.Collapsed;
        DeleteSelectedPartsButton.IsEnabled = selected > 0;
        RescanSelectedPartsButton.IsEnabled = PartsGrid.SelectedItems.OfType<PartItem>().Any(part => part.IsDxf);
    }

    private void PartEdit_SourceUpdated(object? sender, System.Windows.Data.DataTransferEventArgs e)
    {
        var binding = System.Windows.Data.BindingOperations.GetBindingExpression(e.TargetObject, e.Property);
        if (binding != null)
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(binding.UpdateTarget));
    }

    private void PointerTool_Click(object sender, RoutedEventArgs e)
    {
        SheetCanvas.ZoomRectMode = false;
        SheetCanvas.PanMode = false;
    }

    private void PanTool_Click(object sender, RoutedEventArgs e) => SheetCanvas.PanMode = true;

    private void ZoomRectangleTool_Click(object sender, RoutedEventArgs e) => SheetCanvas.ZoomRectMode = true;

    private void FitView_Click(object sender, RoutedEventArgs e) => SheetCanvas.ZoomToFit();

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SheetCanvas.ZoomIn();

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SheetCanvas.ZoomOut();

    private double _partsDockWidth = 195;

    private void TogglePartsDock_Click(object sender, RoutedEventArgs e)
    {
        bool hide = NestingPartsPane.IsVisible;
        if (hide) _partsDockWidth = Math.Max(160, PartsDockColumn.ActualWidth);
        PartsDockColumn.Width = new GridLength(hide ? 0 : _partsDockWidth);
        NestingPartsPane.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PreviousSheet_Click(object sender, RoutedEventArgs e) => SelectAdjacentSheet(-1);

    private void NextSheet_Click(object sender, RoutedEventArgs e) => SelectAdjacentSheet(1);

    private void SelectAdjacentSheet(int direction)
    {
        var patterns = _vm.SelectedSheetGroup?.Patterns;
        if (patterns == null || patterns.Count == 0) return;
        int current = _vm.SelectedNestingPattern == null ? -1 : patterns.ToList().IndexOf(_vm.SelectedNestingPattern);
        int next = Math.Clamp(current + direction, 0, patterns.Count - 1);
        _vm.SelectedNestingPattern = patterns[next];
    }

    private static string? FindProjectPath(IEnumerable<string> paths) =>
        paths.FirstOrDefault(path => path.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase));

    private void HandlePaths(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        var project = FindProjectPath(list);
        if (_vm.IsBusy) return;
        if (project != null) _vm.OpenProject(project);
        else _ = _vm.AddPathsAsync(list);
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            ClearDropPreview();
            e.Effects = _vm.IsIdle ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent(typeof(PartItem)) && _vm.IsIdle)
        {
            e.Effects = DragDropEffects.Copy;
            if (e.Data.GetData(typeof(PartItem)) is PartItem part)
                UpdateDropPreview(e, part);
        }
        else
        {
            ClearDropPreview();
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }
    }

    private void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        if (_vm.IsIdle && e.Data.GetData(typeof(PartItem)) is PartItem part)
        {
            var position = e.GetPosition(SheetCanvas);
            ClearDropPreview();
            if (position.X >= 0 && position.Y >= 0 && position.X <= SheetCanvas.ActualWidth && position.Y <= SheetCanvas.ActualHeight)
            {
                var world = SheetCanvas.WorldFromControl(position);
                if (_vm.TryPlaceManually(part, world.X, world.Y)) SheetCanvas.Focus();
            }
            e.Handled = true;
            return;
        }
        if (!_vm.IsIdle || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        HandlePaths(files);
        e.Handled = true;
    }

    private void NestingPart_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not ListBox list || e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(list, source) is not ListBoxItem item || item.DataContext is not PartItem part)
        {
            _nestingPartDragCandidate = null;
            return;
        }
        _nestingPartDragCandidate = part;
        _nestingPartDragStart = e.GetPosition(list);
        _vm.SelectedPart = part;
    }

    private void NestingPart_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_nestingPartDragCandidate is not { } part || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || sender is not ListBox list)
            return;
        var current = e.GetPosition(list);
        if (Math.Abs(current.X - _nestingPartDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _nestingPartDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _nestingPartDragCandidate = null;
        var data = new DataObject(typeof(PartItem), part);
        DragDrop.DoDragDrop(list, data, DragDropEffects.Copy);
    }

    private void SheetCanvas_DragOver(object sender, DragEventArgs e)
    {
        bool canPlace = _vm.IsIdle && e.Data.GetDataPresent(typeof(PartItem));
        e.Effects = canPlace ? DragDropEffects.Copy : DragDropEffects.None;
        if (canPlace && e.Data.GetData(typeof(PartItem)) is PartItem part)
            UpdateDropPreview(e, part);
        e.Handled = true;
    }

    private void SheetCanvas_DragLeave(object sender, DragEventArgs e) => ClearDropPreview();

    private void UpdateDropPreview(DragEventArgs e, PartItem part)
    {
        var controlPosition = e.GetPosition(SheetCanvas);
        if (controlPosition.X < 0 || controlPosition.Y < 0 ||
            controlPosition.X > SheetCanvas.ActualWidth || controlPosition.Y > SheetCanvas.ActualHeight)
        {
            ClearDropPreview();
            return;
        }

        var center = SheetCanvas.WorldFromControl(controlPosition);
        long now = Environment.TickCount64;
        if (!ReferenceEquals(part, _dropPreviewValidatedPart) ||
            now - _lastDropPreviewValidationTick >= 35 ||
            (center - _lastDropPreviewValidatedCenter).Length >= 3)
        {
            _dropPreviewValidatedPart = part;
            _lastDropPreviewValidatedCenter = center;
            _lastDropPreviewValidationTick = now;
            _dropPreviewValidationError = _vm.CheckManualPlacement(part, center.X, center.Y);
        }
        SheetCanvas.SetDropPreview(part, center, controlPosition, _dropPreviewValidationError);
    }

    private void ClearDropPreview()
    {
        _dropPreviewValidatedPart = null;
        _dropPreviewValidationError = null;
        _lastDropPreviewValidationTick = 0;
        SheetCanvas.SetDropPreview(null, default, default, null);
    }

    private void ClearNesting_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Result == null) return;
        if (ConfirmationDialog.Confirm(this, "Xóa nesting", "Xóa toàn bộ bố trí trên mọi tấm? Danh sách Part sẽ được giữ lại.", "Xóa"))
            _vm.ClearNesting();
    }

    private void SheetCanvas_SelectionChanged(object? sender, EventArgs e)
        => _vm.SetSelectedPlacements(SheetCanvas.SelectedIndices, SheetCanvas.SelectedIndex);

    private void PartPreviewFitZoom_Click(object sender, RoutedEventArgs e) => PartPreview.ZoomToFit();

    private void SelectAllParts_Click(object sender, RoutedEventArgs e) => PartsGrid.SelectAll();

    private void ClearPartSelection_Click(object sender, RoutedEventArgs e) => PartsGrid.UnselectAll();

    private void PartsGrid_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(PartsGrid, source) is not DataGridRow row) return;
        if (row.Item is not PartItem part) return;
        // Nhấp phải vào dòng ngoài selection: chuyển selection sang dòng đó.
        // Nhấp phải vào dòng đã chọn: giữ nguyên nhóm nhiều dòng đang chọn.
        if (!PartsGrid.SelectedItems.Contains(part))
        {
            PartsGrid.UnselectAll();
            row.IsSelected = true;
            PartsGrid.SelectedItem = part;
        }
    }

    private void PartsContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool hasSelection = PartsGrid.SelectedItems.Count > 0;
        if (sender is ContextMenu menu)
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                if (Equals(item.Tag, "requires-selection")) item.IsEnabled = hasSelection;
                if (Equals(item.Tag, "requires-dxf")) item.IsEnabled = SelectedDxfSource != null;
            }
    }

    private PartItem? SelectedDxfSource =>
        PartsGrid.SelectedItems.Count == 1 && PartsGrid.SelectedItem is PartItem { IsDxf: true } part ? part : null;

    private void OpenSelectedDxf_Click(object sender, RoutedEventArgs e) => OpenSelectedDxfLocation(false);

    private void OpenSelectedDxfFolder_Click(object sender, RoutedEventArgs e) => OpenSelectedDxfLocation(true);

    private void OpenSelectedDxfLocation(bool folder)
    {
        if (!_vm.IsIdle || SelectedDxfSource is not { } part) return;
        string? path = folder ? Path.GetDirectoryName(part.SourcePath) : part.SourcePath;
        string title = folder ? "Mở thư mục chứa DXF" : "Mở DXF gốc";
        if (path == null || !(folder ? Directory.Exists(path) : File.Exists(path)))
        {
            ConfirmationDialog.Warn(this, title, $"Không tìm thấy {(folder ? "thư mục" : "file DXF")}:\n{path ?? part.SourcePath}");
            return;
        }

        try
        {
            if (!folder)
            {
                var batch = Directory.GetParent(path);
                var data = _vm.ProjectPath is { } project ? Path.Combine(ProjectStore.DataDirectory(project), "DXF") : null;
                bool repair = batch != null && Guid.TryParseExact(batch.Name, "N", out _) &&
                    string.Equals(batch.Parent?.FullName, data, StringComparison.OrdinalIgnoreCase) &&
                    Core.EditablePartDxf.IsLegacySplitFile(path);
                string prompt = repair
                    ? "Chi tiết này được tách bằng phiên bản cũ. Lưu bản sao .bak và cập nhật cấu trúc file trước khi mở trong CAD?"
                    : "Mở file DXF bằng ứng dụng mặc định của Windows?";
                if (!ConfirmationDialog.Confirm(this, title, $"{prompt}\n\n{path}", "Mở")) return;
                if (repair) Core.EditablePartDxf.RepairLegacySplitFile(path);
            }
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidDataException or ArgumentException or NotSupportedException)
        {
            ConfirmationDialog.Warn(this, title, $"Không thể mở đường dẫn.\n\n{ex.Message}");
        }
    }

    private async void RescanSelectedDxf_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsIdle) return;
        var parts = PartsGrid.SelectedItems.OfType<PartItem>().Where(part => part.IsDxf).ToList();
        if (parts.Count == 0) return;
        if (!ConfirmationDialog.Confirm(this, "Quét lại DXF",
                $"Đọc lại biên dạng của {parts.Count} dòng DXF đã chọn?", "Quét lại"))
            return;
        parts = await _vm.RescanFilesAsync(parts);
        if (parts.Count == 0) return;
        PartPreview.ZoomToFit();
        PartPreview.InvalidateVisual();
        var errors = parts.Where(part => part.HasDxfError).ToList();
        if (errors.Count > 0)
        {
            const int limit = 8;
            string details = string.Join("\n", errors.Take(limit).Select(part => $"{part.Name}: {part.Error}"));
            if (errors.Count > limit) details += $"\n\nCòn {errors.Count - limit} dòng lỗi được đánh dấu trong bảng.";
            ConfirmationDialog.Warn(this, $"Còn {errors.Count} dòng DXF lỗi", details);
        }
        else
            _vm.Toasts.Show(ToastKind.Success, "Đã quét lại DXF", $"{parts.Count} dòng hợp lệ.");
    }

    private async void NestSelectedParts_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsIdle) return;
        if (!PartsGrid.CommitEdit(DataGridEditingUnit.Cell, true) || !PartsGrid.CommitEdit(DataGridEditingUnit.Row, true)) return;
        var parts = PartsGrid.SelectedItems.OfType<PartItem>().ToArray();
        try
        {
            var run = _vm.RunSelectedAsync(parts, () => new NestRunWindow(this, _vm.Settings).ShowDialog() == true);
            if (_vm.IsBusy) MainTabs.SelectedIndex = 3;
            await run;
        }
        catch (Exception ex)
        {
            ConfirmationDialog.Error(this, "Lỗi khi nesting", ex.Message);
        }
    }

    private void PartsGrid_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Delete || PartsGrid.SelectedItems.Count == 0) return;
        DeleteSelectedParts_Click(sender, e);
        e.Handled = true;
    }

    private void DeleteSelectedParts_Click(object sender, RoutedEventArgs e)
    {
        PartsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var selected = PartsGrid.SelectedItems.Cast<PartItem>().ToList();
        int removed = _vm.RemoveParts(selected, message => ConfirmationDialog.Confirm(this, "Xóa chi tiết", message, "Xóa"));
        if (removed == 0) return;
        PartsGrid.UnselectAll();
        _vm.Toasts.Show(ToastKind.Success, "Đã xóa chi tiết", $"Đã xóa {removed} dòng chi tiết.");
    }

    private void DeleteAllParts_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Parts.Count == 0) return;
        _vm.ClearCommand.Execute(null);
        if (_vm.Parts.Count == 0) PartsGrid.UnselectAll();
    }

    private void EditSelectedPartProperties_Click(object sender, RoutedEventArgs e)
    {
        PartsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var selected = PartsGrid.SelectedItems.Cast<PartItem>().ToList();
        if (selected.Count == 0) return;
        bool single = selected.Count == 1;
        var dialog = new Window
        {
            Title = single ? $"Thuộc tính — {selected[0].Name}" : $"Thuộc tính — {selected.Count} dòng Part",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            Width = 500,
            Background = ThemePalette.Brush("BgBrush", Colors.White),
            Foreground = ThemePalette.Brush("TextPrimaryBrush", Colors.Black),
            FontFamily = ThemePalette.AppFontFamily
        };
        UiMotion.AnimateDialog(dialog);
        var panel = new StackPanel { Margin = new Thickness(20), MinWidth = 450 };
        panel.Children.Add(new TextBlock
        {
            Text = single ? "Chỉnh sửa thông tin chi tiết." : $"Đánh dấu thuộc tính muốn áp dụng cho cả {selected.Count} dòng đang chọn. Các thuộc tính không đánh dấu sẽ được giữ nguyên.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemePalette.Brush("TextSecondaryBrush", Colors.DimGray),
            Margin = new Thickness(0, 0, 0, 10)
        });

        TextBox? nameBox = null;
        TextBox? widthBox = null;
        TextBox? heightBox = null;
        if (single)
        {
            nameBox = AddInput(panel, "Tên chi tiết", selected[0].Name);
            if (selected[0].Kind is PartKind.Rect or PartKind.Template)
            {
                bool diameterOnly = selected[0].TemplateShape is StandardPartShape.Circle or StandardPartShape.Polygon;
                widthBox = AddInput(panel, diameterOnly ? "Đường kính / kích thước (mm)" : "Rộng (mm)",
                    (diameterOnly ? selected[0].TemplateSize : selected[0].Width).ToString(CultureInfo.CurrentCulture));
                if (!diameterOnly)
                    heightBox = AddInput(panel, "Cao (mm)", selected[0].Height.ToString(CultureInfo.CurrentCulture));
            }
        }

        var commonPreset = selected.Select(p => p.AssignedPreset ?? _vm.Presets.FirstOrDefault(s =>
            string.Equals(s.Material.Trim(), p.Material.Trim(), StringComparison.OrdinalIgnoreCase) && Math.Round(s.Thickness, 4) == Math.Round(p.Thickness, 4)))
            .Distinct().ToList();
        SheetPreset? initialPreset = commonPreset.Count == 1 ? commonPreset[0] : null;
        var presetRow = new Grid { Margin = new Thickness(0, 5, 0, 7) };
        presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var applyPreset = new CheckBox { Content = "Vật liệu · Độ dày", IsChecked = single && initialPreset != null, VerticalAlignment = VerticalAlignment.Center };
        var presetBox = new ComboBox { ItemsSource = _vm.Presets, DisplayMemberPath = "AssignmentLabel", SelectedItem = initialPreset, Padding = new Thickness(6, 4, 6, 4), IsEnabled = single && initialPreset != null };
        Grid.SetColumn(applyPreset, 0); Grid.SetColumn(presetBox, 1);
        presetRow.Children.Add(applyPreset); presetRow.Children.Add(presetBox);
        applyPreset.Checked += (_, _) => presetBox.IsEnabled = true;
        applyPreset.Unchecked += (_, _) => presetBox.IsEnabled = false;
        panel.Children.Add(presetRow);

        var initialQuantity = single ? selected[0].Quantity.ToString(CultureInfo.CurrentCulture) : "1";
        var qtyRow = new Grid { Margin = new Thickness(0, 5, 0, 7) };
        qtyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        qtyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var applyQuantity = new CheckBox { Content = "Số lượng", IsChecked = single, VerticalAlignment = VerticalAlignment.Center };
        var quantityBox = new TextBox { Text = initialQuantity, Padding = new Thickness(6, 4, 6, 4), IsEnabled = single };
        Grid.SetColumn(applyQuantity, 0); Grid.SetColumn(quantityBox, 1);
        qtyRow.Children.Add(applyQuantity); qtyRow.Children.Add(quantityBox);
        applyQuantity.Checked += (_, _) => quantityBox.IsEnabled = true;
        applyQuantity.Unchecked += (_, _) => quantityBox.IsEnabled = false;
        panel.Children.Add(qtyRow);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(new Button { Content = "Hủy", IsCancel = true, MinWidth = 84, Margin = new Thickness(0, 0, 8, 0) });
        var save = new Button { Content = single ? "Lưu" : $"Áp dụng cho {selected.Count} dòng", IsDefault = true, MinWidth = 130 };
        save.Click += (_, _) =>
        {
            var presetToApply = presetBox.SelectedItem as SheetPreset;
            if (applyPreset.IsChecked == true && presetToApply == null)
            {
                ConfirmationDialog.Warn(dialog, "Chưa chọn cấu hình", "Hãy chọn vật liệu và độ dày từ danh sách khổ tấm.");
                return;
            }
            int? quantity = null;
            if (applyQuantity.IsChecked == true)
            {
                int minimum = selected.Max(part => part.PlacedQuantity);
                if (!int.TryParse(quantityBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int parsedQuantity) ||
                    parsedQuantity < minimum)
                {
                    ConfirmationDialog.Warn(dialog, "Số lượng chưa hợp lệ",
                        $"Số lượng phải là số nguyên lớn hơn hoặc bằng số đã xếp ({minimum}).");
                    return;
                }
                quantity = parsedQuantity;
            }
            if (single && string.IsNullOrWhiteSpace(nameBox?.Text))
            {
                ConfirmationDialog.Warn(dialog, "Tên chưa hợp lệ", "Hãy nhập tên chi tiết.");
                return;
            }
            double width = 0, height = 0;
            if (widthBox != null &&
                (!double.TryParse(widthBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out width) ||
                 !double.IsFinite(width) || width <= 0))
            {
                ConfirmationDialog.Warn(dialog, "Kích thước chưa hợp lệ", "Kích thước phải là số dương hữu hạn.");
                return;
            }
            if (heightBox != null &&
                (!double.TryParse(heightBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out height) ||
                 !double.IsFinite(height) || height <= 0))
            {
                ConfirmationDialog.Warn(dialog, "Kích thước chưa hợp lệ", "Chiều cao phải là số dương hữu hạn.");
                return;
            }
            if (heightBox == null) height = width;
            if (widthBox != null && selected[0].TemplateShape is StandardPartShape.Circle or StandardPartShape.Polygon)
                height = width;

            string? newName = single && nameBox != null ? _vm.UniqueName(nameBox.Text.Trim(), selected[0]) : null;
            var affected = new HashSet<PartItem>();
            if (newName != null && newName != selected[0].Name) affected.Add(selected[0]);
            if (widthBox != null && (!width.Equals(selected[0].Width) || !height.Equals(selected[0].Height))) affected.Add(selected[0]);
            if (applyPreset.IsChecked == true)
                affected.UnionWith(selected.Where(part => !Equals(part.AssignedPreset, presetToApply)));
            if (!_vm.TryPreparePartChanges(affected,
                    message => ConfirmationDialog.Confirm(dialog, "Đổi thuộc tính chi tiết", message, "Gỡ bản xếp và áp dụng")))
                return;

            if (newName != null)
                selected[0].Name = newName;
            if (widthBox != null)
                selected[0].ResizeTemplate(width, height);
            if (applyPreset.IsChecked == true)
                _vm.AssignPresetToParts(selected, presetToApply!);
            if (quantity is { } value)
                foreach (var part in selected) part.Quantity = value;
            dialog.DialogResult = true;
        };
        buttons.Children.Add(save);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        if (dialog.ShowDialog() == true)
        {
            _vm.Toasts.Show(ToastKind.Success, "Đã cập nhật thuộc tính", single ? "Đã lưu thay đổi cho chi tiết." : $"Đã áp dụng thay đổi cho {selected.Count} dòng.");
        }
    }

    private static TextBox AddInput(Panel panel, string label, string value)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 2), Foreground = new SolidColorBrush(Color.FromRgb(82, 101, 122)) });
        var box = new TextBox { Text = value, Padding = new Thickness(7, 5, 7, 5), MinWidth = 320 };
        panel.Children.Add(box);
        return box;
    }

    private void PresetFilter_Changed(object sender, TextChangedEventArgs e)
    {
        if (SheetPresetsGrid?.ItemsSource == null) return;
        if (!SheetPresetsGrid.CommitEdit(DataGridEditingUnit.Cell, true) ||
            !SheetPresetsGrid.CommitEdit(DataGridEditingUnit.Row, true)) return;
        string query = PresetFilter.Text.Trim().Replace(',', '.');
        SheetPresetsGrid.Items.Filter = value => value is SheetPresetRow row &&
            (row.IsNew || row.Material.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             row.ThicknessText.Replace(',', '.').Contains(query, StringComparison.Ordinal));
    }

    private void ScheduleSheetPresetRowsSync()
    {
        if (_sheetPresetRowsSyncQueued) return;
        _sheetPresetRowsSyncQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _sheetPresetRowsSyncQueued = false;
            SyncSheetPresetRows();
        }));
    }

    private void SyncSheetPresetRows()
    {
        if (SheetPresetsGrid == null) return;
        var pendingRows = _sheetPresetRows.Where(row => row.IsNew).ToList();
        var selectedPendingRow = pendingRows.FirstOrDefault(row => SheetPresetsGrid.SelectedItems.Contains(row));
        _syncingSheetPresetRows = true;
        _sheetPresetRows.Clear();
        for (int i = 0; i < _vm.Presets.Count; i++)
            _sheetPresetRows.Add(new SheetPresetRow(_vm.Presets[i], i + 1));
        foreach (var row in pendingRows)
        {
            row.Sequence = _sheetPresetRows.Count + 1;
            _sheetPresetRows.Add(row);
        }

        var selected = selectedPendingRow ?? _sheetPresetRows.FirstOrDefault(row => ReferenceEquals(row.Preset, _vm.SelectedPreset));
        if (selected != null && SheetPresetsGrid.Items.Contains(selected)) SheetPresetsGrid.SelectedItems.Add(selected);
        _syncingSheetPresetRows = false;
    }

    private void SheetPresetsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncingSheetPresetRows && SheetPresetsGrid.SelectedItem is SheetPresetRow { Preset: { } preset })
            _vm.UseSheetPreset(preset);
    }

    private void SheetPresetsGrid_PreviewMouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(SheetPresetsGrid, source) is not DataGridRow row ||
            row.Item is not SheetPresetRow presetRow)
            return;

        if (!SheetPresetsGrid.SelectedItems.Contains(presetRow))
        {
            SheetPresetsGrid.UnselectAll();
            row.IsSelected = true;
            SheetPresetsGrid.SelectedItem = presetRow;
        }
    }

    private void SheetPresetsContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        bool hasSelection = SheetPresetsGrid.SelectedItems.Count > 0;
        foreach (var item in menu.Items.OfType<MenuItem>().Where(item => Equals(item.Tag, "requires-selection")))
            item.IsEnabled = hasSelection;
    }

    private void SelectAllSheetPresets_Click(object sender, RoutedEventArgs e) => SheetPresetsGrid.SelectAll();

    private void ClearSheetPresetSelection_Click(object sender, RoutedEventArgs e) => SheetPresetsGrid.UnselectAll();

    private void FocusSheetPresetRow(SheetPresetRow row)
    {
        SheetPresetsGrid.SelectedItem = row;
        SheetPresetsGrid.ScrollIntoView(row);
        SheetPresetsGrid.CurrentCell = new DataGridCellInfo(row, SheetPresetsGrid.Columns[1]);
        SheetPresetsGrid.BeginEdit();
    }

    private void AddSheetPresetRow_Click(object sender, RoutedEventArgs e)
    {
        if (!SheetPresetsGrid.CommitEdit(DataGridEditingUnit.Cell, true) ||
            !SheetPresetsGrid.CommitEdit(DataGridEditingUnit.Row, true))
            return;

        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            var pending = _sheetPresetRows.FirstOrDefault(row => row.IsNew);
            if (pending != null)
            {
                FocusSheetPresetRow(pending);
                return;
            }

            var row = new SheetPresetRow(_sheetPresetRows.Count + 1);
            _sheetPresetRows.Add(row);
            SheetPresetsGrid.SelectedItems.Clear();
            FocusSheetPresetRow(row);
        }));
    }

    private void SheetPresetsGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
        if (_syncingSheetPresetRows || e.Row.Item is not SheetPresetRow row) return;
        if (e.EditAction == DataGridEditAction.Cancel)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (row.IsNew) _sheetPresetRows.Remove(row);
                else SyncSheetPresetRows();
            }));
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => CommitSheetPresetRow(row)));
    }

    private void CommitSheetPresetRow(SheetPresetRow row)
    {
        if (!_sheetPresetRows.Contains(row)) return;
        string material = row.Material.Trim();
        bool validThickness = double.TryParse(
            row.ThicknessText.Trim().Replace(',', '.'),
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out double thickness);
        if (string.IsNullOrWhiteSpace(material) ||
            string.Equals(material, "Chưa phân loại", StringComparison.OrdinalIgnoreCase) ||
            !(row.Width > 0) || !double.IsFinite(row.Width) ||
            !(row.Height > 0) || !double.IsFinite(row.Height) ||
            !validThickness || !(thickness > 0) || !double.IsFinite(thickness))
        {
            ConfirmationDialog.Warn(this, "Thông tin tấm chưa hợp lệ",
                "Nhập vật liệu và chiều dài, chiều rộng, độ dày lớn hơn 0. Có thể dùng dấu phẩy hoặc dấu chấm thập phân cho độ dày.");
            if (!row.IsNew) SyncSheetPresetRows();
            else FocusSheetPresetRow(row);
            return;
        }

        if (row.Preset is { } original &&
            string.Equals(original.Material, material, StringComparison.Ordinal) &&
            original.Width.Equals(row.Width) &&
            original.Height.Equals(row.Height) &&
            original.Thickness.Equals(thickness) &&
            string.Equals(original.Note, row.Note.Trim(), StringComparison.Ordinal))
            return;

        string profileName = $"{material} · {thickness:0.##} mm · {row.Width:0.##} × {row.Height:0.##} mm";
        var edited = new SheetPreset(profileName, row.Width, row.Height, material, thickness)
        {
            Note = row.Note.Trim()
        };
        bool duplicate = _vm.Presets.Any(preset =>
            !ReferenceEquals(preset, row.Preset) &&
            string.Equals(preset.Material.Trim(), material, StringComparison.OrdinalIgnoreCase) &&
            Math.Round(preset.Thickness, 4) == Math.Round(thickness, 4) &&
            Math.Round(preset.Width, 3) == Math.Round(row.Width, 3) &&
            Math.Round(preset.Height, 3) == Math.Round(row.Height, 3));
        if (duplicate)
        {
            ConfirmationDialog.Warn(this, "Khổ tấm trùng", "Khổ tấm có cùng vật liệu, độ dày và kích thước đã tồn tại.");
            if (!row.IsNew) SyncSheetPresetRows();
            else FocusSheetPresetRow(row);
            return;
        }

        if (row.Preset is { } current)
        {
            _vm.EditSheetPreset(current, edited);
            row.Accept(edited);
        }
        else
        {
            _vm.AddSheetPreset(edited);
            row.Accept(edited);
        }
    }

    private void DeleteSelectedSheetPresets_Click(object sender, RoutedEventArgs e)
    {
        if (!SheetPresetsGrid.CommitEdit(DataGridEditingUnit.Cell, true) ||
            !SheetPresetsGrid.CommitEdit(DataGridEditingUnit.Row, true))
            return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(DeleteSelectedSheetPresetRows));
    }

    private void DeleteSelectedSheetPresetRows()
    {
        var selected = SheetPresetsGrid.SelectedItems.Cast<SheetPresetRow>().ToList();
        var presets = selected.Where(row => row.Preset != null).Select(row => row.Preset!).ToList();
        if (presets.Count > 0 &&
            !ConfirmationDialog.Confirm(this, "Xóa khổ tấm", $"Xóa {presets.Count} khổ tấm đã chọn?", "Xóa"))
            return;

        foreach (var preset in presets) _vm.DeleteSheetPreset(preset);
        foreach (var row in selected.Where(row => row.IsNew)) _sheetPresetRows.Remove(row);
        ScheduleSheetPresetRowsSync();
    }

    private void ExportDxf_Click(object sender, RoutedEventArgs e) => DxfExportFlow.Open(this, _vm);

    private void PreviewReport_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Result == null || _vm.Result.Sheets.Count == 0)
        {
            ConfirmationDialog.Inform(this, "Chưa có kết quả", "Hãy chạy nesting trước khi xem báo cáo.");
            return;
        }

        var errors = _vm.GetExportValidationErrors();
        if (errors.Count > 0)
        {
            ConfirmationDialog.Warn(this, "Kết quả nesting không hợp lệ",
                $"Không thể xem hoặc xuất PDF. {errors[0]}");
            return;
        }

        try
        {
            var report = NestingReportBuilder.Build(_vm);
            var preview = new ReportPreviewWindow(report, () => _vm.GetExportValidationErrors().FirstOrDefault()) { Owner = this };
            preview.ShowDialog();
            if (!string.IsNullOrWhiteSpace(preview.ExportedPath))
                _vm.Toasts.Show(ToastKind.Success, "Đã xuất PDF", System.IO.Path.GetFileName(preview.ExportedPath));
        }
        catch (Exception ex)
        {
            ConfirmationDialog.Error(this, "Lỗi báo cáo", "Không thể tạo bản xem trước: " + ex.Message);
        }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_importingDrawing) { e.Handled = true; return; }
        if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            if (e.Key == System.Windows.Input.Key.S)
            {
                e.Handled = true;
                if (!e.IsRepeat && _vm.IsIdle &&
                    ConfirmationDialog.Confirm(this, "Lưu dự án", "Lưu các thay đổi hiện tại của dự án?", "Lưu"))
                    _vm.SaveProject(false);
                return;
            }
            if (NestingTab.IsSelected &&
                System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase &&
                e.Key is System.Windows.Input.Key.Z or System.Windows.Input.Key.Y)
            {
                e.Handled = true;
                if (e.Key == System.Windows.Input.Key.Z) _vm.UndoNestingEdit();
                else _vm.RedoNestingEdit();
                return;
            }
        }

        if (e.Key == System.Windows.Input.Key.F5)
        {
            e.Handled = true;
            if (!e.IsRepeat) NestSelectedParts_Click(sender, e);
            return;
        }

        if (e.Key == System.Windows.Input.Key.F1 || e.Key == System.Windows.Input.Key.OemQuestion)
        {
            e.Handled = true;
            ToggleShortcutOverlay();
            return;
        }

        if (e.Key == System.Windows.Input.Key.Escape && ShortcutOverlayPopup != null && ShortcutOverlayPopup.IsOpen)
        {
            e.Handled = true;
            ShortcutOverlayPopup.IsOpen = false;
            return;
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_importingDrawing || _vm.IsImportingFiles) { e.Cancel = true; return; }
        if (!_startupProjectReady) return;
        if (_vm.IsProjectDirty &&
            !ConfirmationDialog.Confirm(this, "Thoát Cyclone Nest2D", "Dự án có thay đổi chưa được lưu. Bạn có muốn thoát và bỏ các thay đổi này không?", "Thoát"))
        {
            e.Cancel = true;
            return;
        }
        if (_vm.IsBusy) _vm.CancelCommand.Execute(null);
        try
        {
            _vm.Settings.SaveTo(NestSettings.DefaultFilePath);
        }
        catch (Exception ex)
        {
            if (!ConfirmationDialog.Confirm(this, "Không lưu được thiết lập",
                $"Không thể lưu thiết lập ứng dụng:\n\n{ex.Message}\n\nBạn có muốn thoát mà không lưu thiết lập không?",
                "Thoát"))
                e.Cancel = true;
        }
    }

    private sealed class SheetPresetRow : INotifyPropertyChanged
    {
        private int _sequence;
        private string _material;
        private double _width;
        private double _height;
        private string _thicknessText;
        private string _note;

        public SheetPresetRow(SheetPreset preset, int sequence)
        {
            Preset = preset;
            _sequence = sequence;
            _material = preset.Material;
            _width = preset.Width;
            _height = preset.Height;
            _thicknessText = preset.Thickness.ToString("0.##", CultureInfo.CurrentCulture);
            _note = preset.Note;
        }

        public SheetPresetRow(int sequence)
        {
            _sequence = sequence;
            _material = string.Empty;
            _thicknessText = string.Empty;
            _note = string.Empty;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public SheetPreset? Preset { get; private set; }
        public bool IsNew => Preset == null;

        public int Sequence
        {
            get => _sequence;
            set => Set(ref _sequence, value);
        }

        public string Material
        {
            get => _material;
            set => Set(ref _material, value);
        }

        public double Width
        {
            get => _width;
            set => Set(ref _width, value);
        }

        public double Height
        {
            get => _height;
            set => Set(ref _height, value);
        }

        public string ThicknessText
        {
            get => _thicknessText;
            set => Set(ref _thicknessText, value);
        }

        public string Note
        {
            get => _note;
            set => Set(ref _note, value);
        }

        public void Accept(SheetPreset preset)
        {
            Preset = preset;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Preset)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNew)));
        }

        private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
