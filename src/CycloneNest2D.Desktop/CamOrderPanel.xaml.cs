using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamOrderPanel : UserControl
{
    internal Func<MainViewModel?>? ModelProvider { get; set; }
    internal event Action? PreviewStarting;
    internal event Action<CamOrderPreview?, int, bool>? PreviewChanged;
    private CamEditor? _editor;
    private CamOrderDirection _direction = CamOrderDirection.Nearest;
    private CamInnerOrder _inner = CamInnerOrder.Nearest;
    private CamOrderPreview? _preview;
    private CamOrderBatch? _batch;
    private CancellationTokenSource? _previewCancel;
    private readonly DispatcherTimer _play = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private int _step;
    internal bool IsPlaying => _play.IsEnabled;
    internal bool IsPreparing => _previewCancel != null;
    internal bool HasChanges => _batch != null ? _batch.ChangedCount > 0 : _preview?.Result.Changed == true;
    internal bool IsBatch => _batch != null;

    public CamOrderPanel()
    {
        InitializeComponent();
        _play.Tick += (_, _) =>
        {
            if (_preview == null) { _play.Stop(); return; }
            _step++;
            if (_step >= _preview.Result.Paths.Count) _play.Stop();
            PublishFrame();
        };
        DataContextChanged += (_, e) =>
        {
            if (_editor != null) _editor.PropertyChanged -= EditorChanged;
            _editor = e.NewValue as CamEditor;
            if (_editor != null) _editor.PropertyChanged += EditorChanged;
            Status.Text = "";
            CurrentScope.IsChecked = true;
            QueuePreview();
        };
        Loaded += (_, _) => { if (_previewCancel == null && _preview == null) QueuePreview(); };
        Unloaded += (_, _) => DiscardPreview();
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void EditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CamEditor.Tool))
        {
            Status.Text = "";
            QueuePreview();
            return;
        }
        if (e.PropertyName != nameof(CamEditor.Revision)) return;
        Status.Text = "";
        DiscardPreview();
    }

    private void Direction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !Enum.TryParse(tag, out _direction)) return;
        MoreDirections.SelectedIndex = 0;
        QueuePreview();
    }

    private void More_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || MoreDirections.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !Enum.TryParse(tag, out _direction)) return;
        foreach (var tile in DirectionTiles.Children.OfType<RadioButton>()) tile.IsChecked = false;
        QueuePreview();
    }

    private void Inner_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out _inner)) QueuePreview();
    }

    private void Scope_Click(object sender, RoutedEventArgs e) => QueuePreview();
    private void Retry_Click(object sender, RoutedEventArgs e) => QueuePreview();
    private void Discard_Click(object sender, RoutedEventArgs e) => DiscardPreview();

    internal void DiscardPreview()
    {
        _previewCancel?.Cancel();
        _previewCancel = null;
        _play.Stop();
        _preview = null;
        _batch = null;
        _step = 0;
        CompareCard.Visibility = Visibility.Collapsed;
        Retry.Visibility = Visibility.Visible;
        UndoBanner.Visibility = Show(ModelProvider?.Invoke()?.Cam.CanUndoOrderBatch == true);
        PublishFrame();
    }

    private async void QueuePreview()
    {
        DiscardPreview();
        if (!IsLoaded || !IsEnabled || _editor is not { Tool: CamTool.Order } editor ||
            ModelProvider?.Invoke() is not { IsIdle: true, IsStale: false } model || !ReferenceEquals(model.Cam.Editor, editor)) return;

        PreviewStarting?.Invoke();
        using var cancel = new CancellationTokenSource();
        _previewCancel = cancel;
        int revision = editor.Revision;
        var options = new CamOrderOptions(_direction, _inner);
        bool all = CurrentScope.IsChecked != true;
        Status.Text = "";
        CompareCard.Visibility = Actions.Visibility = Visibility.Visible;
        Compare.Visibility = BatchSummary.Visibility = Retry.Visibility = Visibility.Collapsed;
        ApplyOrder.Visibility = Visibility.Collapsed;
        Discard.Content = "Dừng";
        PreviewInfo.Text = all ? "Đang kiểm tra tất cả mẫu xếp…" : "Đang lập thứ tự xem trước…";
        try
        {
            // Đợi người dùng chọn xong hướng trước khi lấy bản sao kế hoạch trên luồng giao diện.
            await Task.Delay(160, cancel.Token);
            var batch = all ? model.PrepareCamOrderBatch() : null;
            var request = editor.PrepareOptimization();
            var preview = await Task.Run(() =>
            {
                CamOptimizationResult? result;
                if (batch != null)
                {
                    batch.Preview(options, cancel.Token);
                    if (batch.Error != null) throw new InvalidDataException(batch.Error);
                    result = batch.ActiveResult;
                }
                else
                {
                    var proposal = CamOrderPlanner.Plan(request, options, cancel.Token);
                    result = proposal.Result ?? throw new InvalidDataException(proposal.Error ?? "Không có phương án hợp lệ.");
                }
                if (result == null) throw new InvalidDataException("Mẫu đang mở không còn trong danh sách. Hãy chọn lại mẫu.");
                return CamOrderPreview.Create(result, request.Shared, cancel.Token);
            }, cancel.Token);
            if (cancel.IsCancellationRequested || !IsLoaded || !ReferenceEquals(editor, _editor) ||
                editor.Tool != CamTool.Order || editor.Revision != revision || !ReferenceEquals(model.Cam.Editor, editor)) return;
            if (!model.IsIdle || model.IsStale)
            {
                DiscardPreview();
                return;
            }
            _batch = batch;
            ShowPreview(preview);
            bool changes = HasChanges;
            PreviewInfo.Text = changes ? "Mẫu đang mở · Chưa áp dụng"
                : all ? "Tất cả mẫu đã phù hợp với hướng đã chọn." : "Thứ tự đề xuất trùng với thứ tự đang dùng.";
            Compare.Visibility = Show(preview.Result.Changed);
            if (preview.Result.Changed) Compare.Display(preview.Result);
            if (batch != null && changes)
            {
                BatchSummary.Visibility = Visibility.Visible;
                BatchSummary.Text = $"Thay đổi {batch.ChangedCount} mẫu · Tổng chạy không mỗi mẫu tính một lần: " +
                    $"{batch.BeforeTravel:0.##} → {batch.AfterTravel:0.##} mm.";
                if (!preview.Result.Changed) PreviewInfo.Text = "Mẫu đang mở giữ nguyên thứ tự.";
            }
            Discard.Content = "Bỏ qua";
            Actions.Visibility = Show(changes);
            ApplyOrder.Visibility = Show(changes);
            ApplyOrder.IsEnabled = changes;
            ApplyOrder.Content = all ? "Áp dụng cho tất cả mẫu" : "Áp dụng thứ tự";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            if (cancel.IsCancellationRequested) return;
            PreviewInfo.Text = ex.Message;
            Actions.Visibility = Visibility.Collapsed;
            Retry.Visibility = Visibility.Visible;
        }
        finally
        {
            if (ReferenceEquals(_previewCancel, cancel)) _previewCancel = null;
        }
    }

    internal void ShowPreview(CamOrderPreview preview)
    {
        _play.Stop();
        _preview = preview;
        _step = preview.Result.Paths.Count;
        PublishFrame();
    }

    private void PublishFrame() => PreviewChanged?.Invoke(_preview, _step, _play.IsEnabled);

    internal void Pause()
    {
        if (!_play.IsEnabled) return;
        _play.Stop();
        PublishFrame();
    }

    internal void TogglePlayback()
    {
        if (_preview == null) return;
        if (_play.IsEnabled) { Pause(); return; }
        if (_step >= _preview.Result.Paths.Count) _step = 0;
        _play.Start();
        PublishFrame();
    }

    internal void Seek(int step)
    {
        if (_preview == null) return;
        _play.Stop();
        _step = Math.Clamp(step, 0, _preview.Result.Paths.Count);
        PublishFrame();
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => ApplyPreview();

    internal void ApplyPreview()
    {
        if (!HasChanges || _editor is not { Tool: CamTool.Order } editor || _preview is not { } preview) return;
        Pause();
        var batch = _batch;
        if (batch != null && (Window.GetWindow(this) is not { } owner ||
            !ConfirmationDialog.Confirm(owner, "Áp dụng cho tất cả mẫu xếp?", BatchSummary.Text +
                "\nBản vẽ chỉ hiển thị mẫu đang mở. Có thể hoàn tác cả đợt trước lần chỉnh sửa tiếp theo.", "Áp dụng tất cả")))
            return;
        if (!ReferenceEquals(preview, _preview)) return;
        DiscardPreview();
        if (ModelProvider?.Invoke() is not { IsIdle: true, IsStale: false } model ||
            !ReferenceEquals(model.Cam.Editor, editor) || editor.Revision != preview.Result.Revision ||
            (batch == null) != (CurrentScope.IsChecked == true))
        {
            Status.Text = "Mẫu hoặc phạm vi đã thay đổi. Hãy xem trước lại.";
            return;
        }
        if (batch == null)
            Status.Text = editor.ApplyOptimization(preview.Result) ? "Đã áp dụng thứ tự. Ctrl+Z để hoàn tác." : editor.Error;
        else
            Status.Text = model.ApplyCamOrderBatch(batch, out var error)
                ? $"Đã đổi thứ tự trên {batch.ChangedCount} mẫu." : error;
        UndoBanner.Visibility = Show(model.Cam.CanUndoOrderBatch);
    }

    private void UndoBatch_Click(object sender, RoutedEventArgs e)
    {
        if (ModelProvider?.Invoke() is not { } model) return;
        PreviewStarting?.Invoke();
        DiscardPreview();
        Status.Text = model.UndoCamOrderBatch(out var error) ? "Đã hoàn tác đợt sắp xếp." : error;
        UndoBanner.Visibility = Show(model.Cam.CanUndoOrderBatch);
    }
}
