using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Printing;
using Microsoft.Win32;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal sealed partial class ReportPreviewWindow : Window
{
    private readonly NestingReportDocument _allReports;
    private readonly ReportPreviewPreferences _preferences = ReportPreviewPreferences.Load();
    private readonly Func<string?> _getExportBlockReason;
    private NestingReportDocument _report;
    private IReadOnlyList<ReportPage> _pages = [];
    private readonly Dictionary<int, ReportPreviewCanvas> _pageCache = [];
    private readonly Dictionary<int, RenderTargetBitmap> _thumbnailCache = [];
    private readonly DispatcherTimer _refineZoom = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private DispatcherOperation? _anchorUpdate;
    private (int Sheet, int Id) _selection = (-1, 0);
    private Point? _panStart;
    private Vector _panOffset;
    private double _zoomPercent;
    private bool _preferencesChanged;

    public string? ExportedPath { get; private set; }

    public ReportPreviewWindow(NestingReportDocument report, Func<string?> getExportBlockReason)
    {
        InitializeComponent();
        UiMotion.AnimateDialog(this);
        _getExportBlockReason = getExportBlockReason;
        _allReports = report;
        MaterialGroupBox.ItemsSource = report.MaterialGroups.Select(group =>
            new ComboBoxItem { Content = group.Label, Tag = group, ToolTip = group.Label }).ToArray();
        MaterialGroupBox.SelectedIndex = 0;
        _report = MaterialGroupBox.SelectedValue is NestingReportMaterialGroup group ? report.ForGroup(group) : report;

        OrientationBox.Items.Add(new ComboBoxItem { Content = "A4 ngang", Tag = NestingPageOrientation.Landscape });
        OrientationBox.Items.Add(new ComboBoxItem { Content = "A4 dọc", Tag = NestingPageOrientation.Portrait });
        OrientationBox.SelectedValue = _preferences.Orientation;
        PartLabelBox.Items.Add(new ComboBoxItem { Content = "ID", Tag = PartLabelMode.IdNumber });
        PartLabelBox.Items.Add(new ComboBoxItem { Content = "Tên", Tag = PartLabelMode.PartName });
        PartLabelBox.Items.Add(new ComboBoxItem { Content = "Không nhãn", Tag = PartLabelMode.None });
        PartLabelBox.SelectedValue = _preferences.PartLabel;
        OnePage.IsChecked = _preferences.Layout == NestingPageLayout.OnePerPage;
        TwoPages.IsChecked = !OnePage.IsChecked;
        _zoomPercent = _preferences.ZoomPercent;

        OrientationBox.SelectionChanged += ReportSettings_Changed;
        PartLabelBox.SelectionChanged += ReportSettings_Changed;
        OnePage.Checked += ReportSettings_Changed;
        TwoPages.Checked += ReportSettings_Changed;
        MaterialGroupBox.SelectionChanged += ReportGroup_Changed;
        // Wait for the viewport and monitor DPI before choosing the first page's level of detail.
        Loaded += (_, _) => ApplyZoom(newPage: true);
        DpiChanged += (_, _) => { if (IsLoaded) ApplyZoom(); };
        _refineZoom.Tick += (_, _) => ShowPage();
        RefreshPages();
    }

    private void ReportGroup_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (MaterialGroupBox.SelectedValue is not NestingReportMaterialGroup group) return;
        _report = _allReports.ForGroup(group);
        RefreshPages();
    }

    private void ReportSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (OrientationBox.SelectedValue is not NestingPageOrientation orientation ||
            PartLabelBox.SelectedValue is not PartLabelMode partLabel) return;
        _preferences.Orientation = orientation;
        _preferences.Layout = TwoPages.IsChecked == true ? NestingPageLayout.TwoPerPage : NestingPageLayout.OnePerPage;
        _preferences.PartLabel = partLabel;
        _preferencesChanged = true;

        // Preserve the selected sheet, including the lower sheet of a two-up page.
        var current = _pages[Thumbnails.SelectedIndex].Reports;
        RefreshPages(current.FirstOrDefault(slice => slice.SheetIndex == _selection.Sheet) ?? current[0]);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && _preferencesChanged && _preferences.Save() is string reason)
            ConfirmationDialog.Warn(this, "Không lưu được tùy chọn báo cáo", reason);
    }

    protected override void OnClosed(EventArgs e)
    {
        ResetPreviewCache();
        _pages = [];
        base.OnClosed(e);
    }

    private void ResetPreviewCache()
    {
        _anchorUpdate?.Abort();
        _refineZoom.Stop();
        _pageCache.Clear();
        _thumbnailCache.Clear();
    }

    private static void Remember<T>(Dictionary<int, T> cache, int number, T value, int capacity)
    {
        cache[number] = value;
        if (cache.Count > capacity)
            cache.Remove(cache.Keys.MaxBy(key => Math.Abs(key - number)));
    }

    private sealed record Thumbnail(ReportPage Page, string Caption, string Title, Func<Image> Render)
    {
        public Image Drawing => Render();
    }

    private Image CreateThumbnail(ReportPage page)
    {
        const double width = 146;
        var image = new Image { Width = width, Height = width * PageHeight / PageWidth };
        var pages = _pages;
        // Recycled rows get a correctly sized placeholder. Let the main page and input run first.
        void RequestDrawing()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!image.IsLoaded || !ReferenceEquals(pages, _pages)) return;
                try
                {
                    image.Source = DrawThumbnail(page, image);
                }
                catch (InvalidOperationException ex)
                {
                    image.ToolTip = $"Không thể vẽ ảnh thu nhỏ của trang {page.Number}: {ex.Message}";
                }
            }));
        }
        image.Loaded += (_, _) => RequestDrawing();
        image.DpiChanged += (_, _) => { if (image.IsLoaded) RequestDrawing(); };
        return image;
    }

    private RenderTargetBitmap DrawThumbnail(ReportPage page, Image image)
    {
        var dpi = VisualTreeHelper.GetDpi(image);
        var size = new Size(Math.Ceiling(image.Width * dpi.DpiScaleX), Math.Ceiling(image.Height * dpi.DpiScaleY));
        if (_thumbnailCache.TryGetValue(page.Number, out var cached) &&
            cached.PixelWidth == size.Width && cached.PixelHeight == size.Height) return cached;

        var view = new Viewbox
        {
            Child = ReportPageRenderer.CreatePreview(_report, page, _preferences.Orientation,
                _preferences.PartLabel, previewPointToPixel: size.Width / PageWidth * NestingReportPagePlan.DipPerPoint)
        };
        view.Measure(size);
        view.Arrange(new Rect(size));
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        bitmap.Freeze();
        Remember(_thumbnailCache, page.Number, bitmap, 20);
        return bitmap;
    }

    private void RefreshPages(ReportSlice? previous = null)
    {
        ResetPreviewCache();
        _pages = NestingReportPagePlan.Build(_report, _preferences.Orientation, _preferences.Layout);
        if (_pages.Count == 0) throw new InvalidOperationException("Không có tấm để xem trước.");
        Thumbnails.ItemsSource = _pages.Select(page =>
        {
            var labels = page.Reports.Select(slice => _report.SheetSummaries[slice.SheetIndex]);
            string caption = "Tấm " + string.Join(" và ", labels.Select(sheet => sheet.NestNumber.ToString("00")));
            if (page.Reports[0].PartPageIndex > 0) caption += " · tiếp";
            return new Thumbnail(page, caption, string.Join(Environment.NewLine, labels.Select(sheet => sheet.PlateName)),
                () => CreateThumbnail(page));
        }).ToArray();

        int index = 0;
        if (previous != null)
        {
            // Reflow can change how many continuation pages are needed for the table.
            index = _pages.Last(page => page.Reports.Any(slice =>
                slice.SheetIndex == previous.SheetIndex && slice.RowStart <= previous.RowStart)).Number - 1;
        }
        Thumbnails.SelectedIndex = index;
    }

    private void Thumbnails_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Thumbnails.SelectedItem is not Thumbnail item)
        {
            // Ctrl-click can deselect the active thumbnail. Keep a page selected.
            if (e.RemovedItems.Count > 0 && Thumbnails.Items.Contains(e.RemovedItems[0]))
                Thumbnails.SelectedItem = e.RemovedItems[0];
            return;
        }
        ShowSelection(-1, 0);
        if (IsLoaded) ApplyZoom(newPage: true);
        Thumbnails.ScrollIntoView(item);
        PageScrollViewer.ScrollToHome();
        PageText.Text = $"Trang {item.Page.Number} / {_pages.Count}";
        Previous.IsEnabled = item.Page.Number > 1;
        Next.IsEnabled = item.Page.Number < _pages.Count;
    }

    private void ShowPage()
    {
        _refineZoom.Stop();
        if (Thumbnails.SelectedItem is not Thumbnail item) return;
        double scale = VisualTreeHelper.GetDpi(Paper).DpiScaleX * NestingReportPagePlan.DipPerPoint * _zoomPercent / 100;
        try
        {
            if (!_pageCache.TryGetValue(item.Page.Number, out var page) || page.Detail?.CanReuse(scale) != true)
            {
                page = ReportPageRenderer.CreatePreview(_report, item.Page, _preferences.Orientation,
                    _preferences.PartLabel, ShowSelection, previewPointToPixel: scale);
                Remember(_pageCache, item.Page.Number, page, 3);
            }
            page.Selection?.Highlight(_selection);
            if (ReferenceEquals(Paper.Child, page)) return;
            page.LayoutTransform = new ScaleTransform(_zoomPercent / 100, _zoomPercent / 100);
            Paper.Child = page;
        }
        catch (InvalidOperationException ex)
        {
            Paper.Child = new TextBlock { Text = $"Không thể vẽ trang {item.Page.Number}: {ex.Message}", Margin = new Thickness(12) };
        }
    }

    private void ShowSelection(int sheetIndex, int partId)
    {
        _selection = (sheetIndex, partId);
        if (sheetIndex >= 0)
        {
            var sheet = _report.SheetSummaries[sheetIndex];
            var part = sheet.Parts.First(item => item.Id == partId);
            SelectionText.Text = $"Tấm {sheet.NestNumber:00}   ·   ID {part.Id:00}   ·   {part.Name}   ·   {part.QuantityOnSheet} chi tiết";
            SelectionText.ToolTip = SelectionText.Text;
            ClearSelection.Visibility = Visibility.Visible;
        }
        else
        {
            SelectionText.Text = "Chọn chi tiết trên sơ đồ hoặc trong bảng để đối chiếu";
            SelectionText.ToolTip = null;
            ClearSelection.Visibility = Visibility.Collapsed;
        }
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        ShowSelection(-1, 0);
        if (Paper.Child is ReportPreviewCanvas page) page.Selection?.Highlight(_selection);
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => MoveToPage(Thumbnails.SelectedIndex - 1);
    private void Next_Click(object sender, RoutedEventArgs e) => MoveToPage(Thumbnails.SelectedIndex + 1);

    private void MoveToPage(int index) => Thumbnails.SelectedIndex = Math.Clamp(index, 0, _pages.Count - 1);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is TextBox ||
            MaterialGroupBox.IsDropDownOpen || OrientationBox.IsDropDownOpen || PartLabelBox.IsDropDownOpen) return;
        switch (e.Key)
        {
            case Key.Escape when _selection.Sheet >= 0: ClearSelection_Click(sender, e); break;
            case Key.PageUp: Previous_Click(sender, e); break;
            case Key.PageDown: Next_Click(sender, e); break;
            case Key.Left when e.OriginalSource is not ComboBox: Previous_Click(sender, e); break;
            case Key.Right when e.OriginalSource is not ComboBox: Next_Click(sender, e); break;
            case Key.Add or Key.OemPlus: ZoomIn_Click(sender, e); break;
            case Key.Subtract or Key.OemMinus: ZoomOut_Click(sender, e); break;
            case Key.D0 or Key.NumPad0: FitPage_Click(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private void SavePdf_Click(object sender, RoutedEventArgs e)
    {
        var options = new PdfExportOptionsWindow(_report, _preferences.Orientation, _preferences.Layout, _preferences) { Owner = this };
        if (options.ShowDialog() != true || options.Selection is not { } selection) return;
        var dialog = new SaveFileDialog
        {
            Title = "Xuất báo cáo PDF",
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = BuildDefaultPdfFileName()
        };
        if (WpfDialogService.PickSavePath(this, dialog) is not { } path) return;
        try
        {
            var pages = NestingReportPagePlan.SelectPages(_pages, selection.PageSelection, selection.FromPage, selection.ToPage);
            if (!ConfirmOutput(pages, "Xuất PDF", "Xuất tiếp")) return;
            PdfReportWriter.Write(_report, path, _preferences.Orientation, _preferences.Layout, _preferences.PartLabel,
                selection.PageSelection, selection.FromPage, selection.ToPage);
            ExportedPath = path;
            ConfirmationDialog.Inform(this, "Xuất PDF thành công", $"Đã tạo PDF tại:\n{path}");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ConfirmationDialog.Error(this, "Lỗi xuất PDF", "Không tạo được PDF: " + ex.Message);
        }
    }

    private bool ConfirmOutput(IEnumerable<ReportPage> pages, string action, string confirmButton)
    {
        var modified = pages.SelectMany(page => page.Reports).Select(entry => entry.SheetIndex).Distinct()
            .Select(index => _report.SheetSummaries[index]).Where(sheet => sheet.ModifiedSheetCount > 0)
            .Select(sheet => $"• {sheet.PlateName} ({sheet.ModifiedSheetCount}/{sheet.PlateQuantity} tấm)").ToArray();
        if (modified.Length > 0 &&
            !ConfirmationDialog.ConfirmWarning(this, "Bản xếp đã chỉnh sửa",
                $"Các trang đã chọn có bản xếp đã chỉnh sửa. {action} theo bố trí hiện tại?\n\n{string.Join("\n", modified)}",
                confirmButton))
            return false;
        if (_getExportBlockReason() is not { } reason) return true;
        ConfirmationDialog.Warn(this, $"Không thể {action.ToLowerInvariant()}", reason);
        return false;
    }

    private string BuildDefaultPdfFileName()
    {
        var firstSheet = _report.SheetSummaries[0].Sheet;
        string baseName = $"bao_cao_{_report.ProjectName}_{firstSheet.Material}_{firstSheet.Thickness:0.###}mm";
        char[] invalid = Path.GetInvalidFileNameChars();
        return string.Concat(baseName.Select(character =>
            Array.IndexOf(invalid, character) >= 0 ? '_' : character)) + ".pdf";
    }

    private void PrintReport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new PrintDialog();
            dialog.PrintTicket ??= new PrintTicket();
            dialog.PrintTicket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
            dialog.PrintTicket.PageOrientation = _preferences.Orientation == NestingPageOrientation.Landscape
                ? System.Printing.PageOrientation.Landscape : System.Printing.PageOrientation.Portrait;
            if (dialog.ShowDialog() != true) return;

            if (dialog.PrintTicket?.PageOrientation == System.Printing.PageOrientation.Portrait)
                OrientationBox.SelectedValue = NestingPageOrientation.Portrait;
            else if (dialog.PrintTicket?.PageOrientation == System.Printing.PageOrientation.Landscape)
                OrientationBox.SelectedValue = NestingPageOrientation.Landscape;
            if (!ConfirmOutput(_pages, "In báo cáo", "In tiếp")) return;

            var document = new FixedDocument();
            double printableWidth = dialog.PrintableAreaWidth;
            double printableHeight = dialog.PrintableAreaHeight;
            if (!(printableWidth > 0 && printableHeight > 0))
            {
                printableWidth = PageWidth;
                printableHeight = PageHeight;
            }
            foreach (var page in _pages)
            {
                var fixedPage = new FixedPage { Width = printableWidth, Height = printableHeight, Background = Brushes.White };
                var view = new Viewbox
                {
                    Width = printableWidth, Height = printableHeight, Stretch = Stretch.Uniform,
                    Child = ReportPageRenderer.CreatePreview(_report, page, _preferences.Orientation, _preferences.PartLabel)
                };
                fixedPage.Children.Add(view);
                fixedPage.Measure(new Size(printableWidth, printableHeight));
                fixedPage.Arrange(new Rect(0, 0, printableWidth, printableHeight));
                fixedPage.UpdateLayout();
                var content = new PageContent();
                ((IAddChild)content).AddChild(fixedPage);
                document.Pages.Add(content);
            }
            dialog.PrintDocument(document.DocumentPaginator, "Cyclone Nest2D - Báo cáo nesting theo tấm");
        }
        catch (Exception ex)
        {
            ConfirmationDialog.Error(this, "Lỗi in", "Không thể in báo cáo: " + ex.Message);
        }
    }

    private double PageWidth => NestingReportPagePlan.PageWidthDip(_preferences.Orientation);
    private double PageHeight => NestingReportPagePlan.PageHeightDip(_preferences.Orientation);

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoomPercent + 10);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoomPercent - 10);
    private void FitPage_Click(object sender, RoutedEventArgs e) => SetFit(ReportZoomMode.Page);
    private void FitWidth_Click(object sender, RoutedEventArgs e) => SetFit(ReportZoomMode.Width);

    private void SetFit(ReportZoomMode mode)
    {
        _preferences.ZoomMode = mode;
        _preferencesChanged = true;
        ApplyZoom();
        PageScrollViewer.ScrollToHome();
    }

    private void Preview_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsLoaded && _preferences.ZoomMode != ReportZoomMode.Custom) ApplyZoom();
    }

    private void ZoomBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplyZoomText();
        e.Handled = true;
    }

    private void ZoomBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ApplyZoomText();

    private void ApplyZoomText()
    {
        if (ZoomBox.Text == $"{_zoomPercent:0.#}%") return;
        string input = ZoomBox.Text.Trim().TrimEnd('%').Trim();
        if ((double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
             double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value))
            SetZoom(value);
        else
            ZoomBox.Text = $"{_zoomPercent:0.#}%";
    }

    private void PreviewScrollViewer_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        SetZoom(_zoomPercent + (e.Delta > 0 ? 10 : -10), e.GetPosition(PageScrollViewer));
        e.Handled = true;
    }

    private void Paper_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (PageScrollViewer.ScrollableWidth <= 0 && PageScrollViewer.ScrollableHeight <= 0) return;
        _panStart = e.GetPosition(PageScrollViewer);
        _panOffset = new Vector(PageScrollViewer.HorizontalOffset, PageScrollViewer.VerticalOffset);
    }

    private void Paper_MouseMove(object sender, MouseEventArgs e)
    {
        if (_panStart is not Point origin || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(PageScrollViewer) - origin;
        if (!Paper.IsMouseCaptured)
        {
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (!Paper.CaptureMouse()) return;
            Paper.Cursor = Cursors.SizeAll;
        }
        PageScrollViewer.ScrollToHorizontalOffset(_panOffset.X - delta.X);
        PageScrollViewer.ScrollToVerticalOffset(_panOffset.Y - delta.Y);
        e.Handled = true;
    }

    private void Paper_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _panStart = null;
        if (!Paper.IsMouseCaptured) return;
        Paper.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void Paper_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _panStart = null;
        Paper.Cursor = null;
    }

    private void SetZoom(double percent, Point? anchor = null)
    {
        if (Paper.Child is not Canvas canvas) return;
        var viewport = PageScrollViewer;
        Point target = anchor ?? new Point(viewport.ViewportWidth / 2, viewport.ViewportHeight / 2);
        var before = viewport.TranslatePoint(target, canvas);
        _preferences.ZoomMode = ReportZoomMode.Custom;
        _preferences.ZoomPercent = Math.Round(Math.Clamp(percent, 10, 500), 1);
        _preferencesChanged = true;
        ApplyZoom();
        // Use the next layout pass rather than forcing synchronous layout on every wheel event.
        _anchorUpdate = Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(canvas, Paper.Child)) return;
            var delta = canvas.TranslatePoint(before, viewport) - target;
            viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset + delta.X);
            viewport.ScrollToVerticalOffset(viewport.VerticalOffset + delta.Y);
        }, DispatcherPriority.Loaded);
    }

    private void ApplyZoom(bool newPage = false)
    {
        _anchorUpdate?.Abort();
        _anchorUpdate = null;
        double percent = _preferences.ZoomPercent;
        if (_preferences.ZoomMode != ReportZoomMode.Custom && PageScrollViewer.ActualWidth > 0)
        {
            double width = PageScrollViewer.ActualWidth - 2 * (Paper.Margin.Left + Paper.BorderThickness.Left) - 2;
            double height = PageScrollViewer.ActualHeight - 2 * (Paper.Margin.Top + Paper.BorderThickness.Top) - 2;
            if (_preferences.ZoomMode == ReportZoomMode.Width && width / PageWidth > height / PageHeight)
                width -= SystemParameters.VerticalScrollBarWidth;
            double fit = _preferences.ZoomMode == ReportZoomMode.Page
                ? Math.Min(width / PageWidth, height / PageHeight)
                : width / PageWidth;
            percent = Math.Clamp(Math.Floor(fit * 1000) / 10, 10, 500);
        }

        _zoomPercent = percent;
        if (newPage) ShowPage();
        else if (Paper.Child is Canvas canvas)
        {
            // Scale the existing vector image immediately. Only rebuild tiny holes after zoom settles.
            canvas.LayoutTransform = new ScaleTransform(percent / 100, percent / 100);
            _refineZoom.Stop();
            _refineZoom.Start();
        }
        ZoomBox.Text = $"{percent:0.#}%";
        ZoomIn.IsEnabled = percent < 500;
        ZoomOut.IsEnabled = percent > 10;
        FitPage.IsChecked = _preferences.ZoomMode == ReportZoomMode.Page;
        FitWidth.IsChecked = _preferences.ZoomMode == ReportZoomMode.Width;
    }
}
