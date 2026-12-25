using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamOrderPanel : UserControl
{
    internal Func<MainViewModel?>? ModelProvider { get; set; }
    private CamEditor? _editor;
    private CamOrderDirection _direction = CamOrderDirection.Nearest;
    private CamOptimizationResult? _proposal;
    private CancellationTokenSource? _previewCancel, _batchCancel;
    private readonly DispatcherTimer _play = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private int _step;
    private bool _syncing, _busy;

    public CamOrderPanel()
    {
        InitializeComponent();
        NearestTile.IsChecked = true;
        _play.Tick += (_, _) =>
        {
            if (_proposal == null || ++_step >= _proposal.Paths.Count) StopPlayback();
            PreviewDrawing.SetStep(_step);
            UpdateStep();
        };
        DataContextChanged += (_, e) =>
        {
            if (_editor != null) _editor.PropertyChanged -= EditorChanged;
            _editor = e.NewValue as CamEditor;
            if (_editor != null) _editor.PropertyChanged += EditorChanged;
            QueuePreview();
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) QueuePreview(); else StopWork(); };
        Unloaded += (_, _) => StopWork();
        Loaded += (_, _) => QueuePreview();
    }

    private void StopWork()
    {
        _previewCancel?.Cancel();
        _batchCancel?.Cancel();
        StopPlayback();
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CamEditor.Revision)) QueuePreview();
    }

    private CamOrderOptions Options => new(_direction, (CamInnerOrder)Math.Max(0, InnerDirection.SelectedIndex));
    private void Direction_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not ToggleButton { Tag: string tag } || !Enum.TryParse(tag, out _direction)) return;
        _syncing = true;
        try
        {
            foreach (var tile in DirectionTiles.Children.OfType<ToggleButton>()) tile.IsChecked = Equals(tile.Tag, tag);
            MoreDirections.SelectedIndex = 0;
        }
        finally { _syncing = false; }
        QueuePreview();
    }

    private void More_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || !IsLoaded || MoreDirections.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !Enum.TryParse(tag, out CamOrderDirection direction)) return;
        _direction = direction;
        _syncing = true;
        try { foreach (var tile in DirectionTiles.Children.OfType<ToggleButton>()) tile.IsChecked = false; }
        finally { _syncing = false; }
        QueuePreview();
    }

    private void Inner_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) QueuePreview(); }
    private void Scope_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) UpdateActions(); }

    private async void QueuePreview()
    {
        if (!IsLoaded || !IsVisible) return;
        _previewCancel?.Cancel();
        StopPlayback();
        _proposal = null;
        PreviewDrawing.SetPlan(null);
        ApplyOrder.IsEnabled = false;
        UpdateActions();
        if (_editor is not { } editor) return;
        using var cancel = new CancellationTokenSource();
        _previewCancel = cancel;
        var request = editor.PrepareOptimization();
        var options = Options;
        PreviewInfo.Text = "Đang xem trước…";
        try
        {
            await Task.Delay(180, cancel.Token);
            var proposal = await Task.Run(() => CamOrderPlanner.Plan(request, options, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || !IsVisible || !ReferenceEquals(editor, _editor)) return;
            _proposal = proposal.Result;
            if (_proposal == null)
            {
                PreviewInfo.Text = proposal.Error ?? "Không có phương án hợp lệ.";
                PreviewStep.Text = "";
            }
            else
            {
                _step = _proposal.Paths.Count;
                PreviewDrawing.SetPlan(_proposal);
                UpdateStep();
                PreviewInfo.Text = $"Chạy không {_proposal.Before.Travel:0.##} → {_proposal.After.Travel:0.##} mm. " +
                    "Sơ đồ thứ tự trong vùng có chi tiết.";
            }
            UpdateActions();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException)
        {
            if (!cancel.IsCancellationRequested) PreviewInfo.Text = ex.Message;
        }
        finally { if (ReferenceEquals(_previewCancel, cancel)) _previewCancel = null; }
    }

    private void UpdateActions()
    {
        ApplyOrder.IsEnabled = !_busy && _proposal != null && (_proposal.Changed || CurrentScope.IsChecked != true);
        UndoBatch.Visibility = ModelProvider?.Invoke()?.Cam.CanUndoOrderBatch == true ? Visibility.Visible : Visibility.Collapsed;
        UndoBatch.IsEnabled = !_busy;
    }

    private void UpdateStep() => PreviewStep.Text = _proposal == null ? "" :
        $"{_step} / {_proposal.Paths.Count} đường" + (_proposal.Paths.Count > 250 ? " · Hiện tối đa 250 đường đầu" : "");
    private void StopPlayback() { _play.Stop(); if (PlayPreview != null) PlayPreview.Content = "Phát"; }
    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_proposal == null) return;
        if (_play.IsEnabled) { StopPlayback(); return; }
        if (_step >= _proposal.Paths.Count) _step = 0;
        PreviewDrawing.SetStep(_step);
        UpdateStep();
        PlayPreview.Content = "Tạm dừng";
        _play.Start();
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _editor is not { } editor || _proposal is not { } proposal ||
            Window.GetWindow(this) is not { } owner) return;
        StopPlayback();
        Status.Text = "";
        if (CurrentScope.IsChecked == true)
        {
            if (ConfirmationDialog.Confirm(owner, "Áp dụng thứ tự", 
                $"Chạy không {proposal.Before.Travel:0.##} → {proposal.After.Travel:0.##} mm. Áp dụng cho mẫu đang mở?", "Áp dụng") &&
                !editor.ApplyOptimization(proposal))
                Status.Text = string.IsNullOrEmpty(editor.Error) ? "Hãy xem trước lại." : editor.Error;
            return;
        }
        if (ModelProvider?.Invoke() is not { } model) return;
        using var cancel = new CancellationTokenSource();
        _batchCancel = cancel;
        _busy = true;
        Inputs.IsEnabled = false;
        UpdateActions();
        Status.Text = "Đang kiểm tra tất cả mẫu…";
        try
        {
            var batch = model.PrepareCamOrderBatch();
            var options = Options;
            await Task.Run(() => batch.Preview(options, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || !IsVisible || !ReferenceEquals(editor, _editor)) return;
            if (batch.Error != null) { Status.Text = batch.Error; return; }
            if (batch.ChangedCount == 0) { Status.Text = "Tất cả mẫu đã phù hợp."; return; }
            if (!ConfirmationDialog.Confirm(owner, "Áp dụng cho tất cả mẫu",
                $"{batch.ChangedCount} mẫu sẽ đổi thứ tự. Chạy không tổng {batch.BeforeTravel:0.##} → {batch.AfterTravel:0.##} mm.", "Áp dụng")) return;
            Status.Text = model.ApplyCamOrderBatch(batch, out var error) ? "Đã áp dụng cho các mẫu." : error;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { Status.Text = ""; }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        { Status.Text = ex.Message; }
        finally
        {
            _batchCancel = null;
            _busy = false;
            Inputs.IsEnabled = true;
            UpdateActions();
        }
    }

    private void UndoBatch_Click(object sender, RoutedEventArgs e)
    {
        if (ModelProvider?.Invoke() is not { } model) return;
        Status.Text = model.UndoCamOrderBatch(out var error) ? "Đã hoàn tác đợt sắp xếp." : error;
        UpdateActions();
        QueuePreview();
    }
}
