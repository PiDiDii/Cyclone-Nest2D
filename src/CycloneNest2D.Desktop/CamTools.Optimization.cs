using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamTools
{
    private CancellationTokenSource? _optimization;
    private CamOptimizationMode _mode = CamOptimizationMode.Quick;
    private CamOptimizationResult? _pending;
    private string? _suggestionTechnology;

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag } || !Enum.TryParse(tag, out CamOptimizationMode mode)) return;
        foreach (var button in OptimizeModes.Children.OfType<ToggleButton>())
            button.IsChecked = button == sender;
        if (_mode != mode) ResetOptimization();
        _mode = mode;
    }

    private void ResetOptimization()
    {
        _optimization?.Cancel();
        if (_pending != null) OrderSelector.DiscardPreview();
        _pending = null;
        _suggestionTechnology = null;
        OptimizeResult.Visibility = Visibility.Collapsed;
        OrderLength.Text = "";
    }

    internal void TechnologyChanged()
    {
        if (_suggestionTechnology == null || _suggestionTechnology == TechnologyProvider?.Invoke()?.Key) return;
        ResetOptimization();
        OrderLength.Text = "Công nghệ đã đổi. Hãy tìm gợi ý mới.";
    }

    private void BeginOptimization(CancellationTokenSource cancel, string title)
    {
        OrderSelector.DiscardPreview();
        ResetOptimization();
        _optimization = cancel;
        OptimizeModes.IsEnabled = LearningButton.IsEnabled = OrderSelector.IsEnabled = false;
        StartOptimize.Visibility = Visibility.Collapsed;
        OptimizeRunningTitle.Text = title;
        OptimizeRunning.Visibility = CancelOptimize.Visibility = Visibility.Visible;
    }

    private void EndOptimization()
    {
        _optimization = null;
        OptimizeModes.IsEnabled = LearningButton.IsEnabled = OrderSelector.IsEnabled = true;
        StartOptimize.Visibility = Visibility.Visible;
        OptimizeRunning.Visibility = CancelOptimize.Visibility = Visibility.Collapsed;
    }

    private bool IsCurrent(CamEditor editor, int revision, CancellationTokenSource cancel) =>
        !cancel.IsCancellationRequested && IsLoaded && ReferenceEquals(editor, _editor) &&
        OrderModelProvider?.Invoke() is { IsIdle: true, IsStale: false } model && ReferenceEquals(model.Cam.Editor, editor) &&
        editor.Tool == CamTool.Order && editor.Revision == revision;

    private void DisplayOptimization(CamOrderPreview preview, string title, string? detail = null, string? technology = null)
    {
        var result = preview.Result;
        _pending = result;
        _suggestionTechnology = technology;
        OrderSelector.ShowPreview(preview);
        OptimizeResultTitle.Text = title;
        OptimizeCompare.Display(result);
        OptimizeExplanation.Text = detail ?? result.Message;
        ApplyOptimize.IsEnabled = result.Changed;
        OptimizeResult.Visibility = Visibility.Visible;
        OptimizeResult.BringIntoView();
    }

    private async void StartOptimize_Click(object sender, RoutedEventArgs e)
    {
        if (_editor is not { Tool: CamTool.Order } editor || _optimization != null) return;
        var request = editor.PrepareOptimization();
        var mode = _mode;
        using var cancel = new CancellationTokenSource();
        BeginOptimization(cancel, "Đang tối ưu thứ tự cắt…");
        try
        {
            var preview = await Task.Run(() =>
            {
                var result = CamOptimizer.Run(request, mode, cancel.Token);
                return CamOrderPreview.Create(result, request.Shared, cancel.Token);
            }, cancel.Token);
            if (IsCurrent(editor, request.Revision, cancel))
                DisplayOptimization(preview, preview.Result.Changed ? "Phương án đề xuất · Chưa áp dụng" : "Giữ phương án hiện tại");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            if (IsCurrent(editor, request.Revision, cancel)) OrderLength.Text = $"Không thể tối ưu. {ex.Message}";
        }
        finally { EndOptimization(); }
    }

    internal void DiscardOrderPreview()
    {
        if (_pending != null || _optimization != null) ResetOptimization();
        else OrderSelector.DiscardPreview();
    }

    internal bool CancelRunningOrder()
    {
        if (OrderSelector.IsPlaying) OrderSelector.Pause();
        else if (_optimization != null || OrderSelector.IsPreparing) DiscardOrderPreview();
        else return false;
        return true;
    }

    internal void ApplyPreview()
    {
        if (_pending != null) ApplyOptimization();
        else OrderSelector.ApplyPreview();
    }

    private void ApplyOptimize_Click(object sender, RoutedEventArgs e) => ApplyOptimization();

    private void ApplyOptimization()
    {
        if (_editor is not { Tool: CamTool.Order } editor || _pending is not { Changed: true } result) return;
        TechnologyChanged();
        if (_pending == null) return;
        if (OrderModelProvider?.Invoke() is not { IsIdle: true, IsStale: false } model ||
            !ReferenceEquals(model.Cam.Editor, editor))
        {
            ResetOptimization();
            OrderLength.Text = "Bản xếp đã thay đổi. Hãy mở lại mẫu.";
            return;
        }
        bool applied = editor.ApplyOptimization(result);
        ResetOptimization();
        OrderLength.Text = applied ? "Đã áp dụng phương án cho mẫu đang mở. Ctrl+Z để hoàn tác." : editor.Error;
    }

    private void DiscardOptimize_Click(object sender, RoutedEventArgs e) => ResetOptimization();
    private void CancelOptimize_Click(object sender, RoutedEventArgs e)
    {
        ResetOptimization();
        OrderLength.Text = "Đã yêu cầu dừng. Kế hoạch hiện tại được giữ nguyên.";
    }
}
