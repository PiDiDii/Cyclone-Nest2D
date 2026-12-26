using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamPage
{
    private bool _movingTimeline, _showingPreview;

    private void OrderPreviewChanged(CamOrderPreview? preview, int step, bool playing)
    {
        _showingPreview = preview != null;
        Drawing.SetOrderPreview(preview, step);
        PreviewKey.Visibility = preview?.Result.Changed == true ? Visibility.Visible : Visibility.Collapsed;
        PreviewActions.Visibility = preview != null && Technology.OrderSelector.HasChanges ? Visibility.Visible : Visibility.Collapsed;
        if (Drawing.Editor?.Tool != CamTool.Order) return;
        if (preview == null)
        {
            PlaybackDock.Visibility = Visibility.Collapsed;
            return;
        }

        var result = preview.Result;
        bool batch = Technology.OrderSelector.IsBatch;
        ApplyPreview.Content = batch ? "Áp dụng tất cả" : "Áp dụng";
        PlaybackTitle.Text = Technology.OrderSelector.HasChanges
            ? batch ? "Tất cả mẫu · Chưa áp dụng" : "Xem trước · Chưa áp dụng"
            : "Thứ tự hiện tại";
        PlaybackTitle.ToolTip = PlaybackTitle.Text;
        PlaybackDetail.Text = step > 0 && step < result.Paths.Count
            ? $"Đường {step}/{result.Paths.Count} · {result.Paths[step - 1].PartLabel}"
            : $"{step}/{result.Paths.Count} đường · " + (result.Changed
                ? $"Chạy không {result.Before.Travel:N2} → {result.After.Travel:N2} mm"
                : $"Chạy không {result.After.Travel:N2} mm");
        SetTimeline(step, result.Paths.Count, true, playing);
    }

    private void Frame_Changed(object? sender, EventArgs e)
    {
        if (Drawing.Editor is not { Tool: CamTool.Simulation } editor) return;
        Drawing.RefreshSimulation();
        ShowSimulationFrame(editor);
    }

    private void ShowSimulationFrame(CamEditor editor)
    {
        var simulation = editor.Simulation;
        if (simulation.Current is not { } current)
        {
            PlaybackDock.Visibility = Visibility.Collapsed;
            return;
        }
        _showingPreview = false;
        PlaybackTitle.Text = simulation.Progress >= 1 ? "Đã phát hết" : Technology.IsPlaying ? "Đang phát"
            : simulation.Progress > 0 ? "Tạm dừng" : "Sẵn sàng chạy thử";
        PlaybackTitle.ToolTip = PlaybackTitle.Text;
        PlaybackDetail.Text = $"{simulation.Progress:P1} · Đường {editor.PathNumbers[current.PathId]}/{editor.Paths.Count}";
        SetTimeline(simulation.Progress, 1, false, Technology.IsPlaying);
    }

    private void SetTimeline(double value, double maximum, bool preview, bool playing)
    {
        _movingTimeline = true;
        try
        {
            if (PlaybackDock.Visibility != Visibility.Visible || preview != Timeline.IsSnapToTickEnabled)
            {
                PlaybackDock.Visibility = Visibility.Visible;
                Speed.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
                Timeline.IsSnapToTickEnabled = preview;
                Timeline.SmallChange = preview ? 1 : .001;
                Timeline.LargeChange = preview ? 5 : .01;
                AutomationProperties.SetName(Timeline, preview ? "Tiến độ xem trước thứ tự" : "Tiến độ mô phỏng");
            }
            Timeline.Maximum = maximum;
            Timeline.Value = value;
            PlayIcon.Data = (Geometry)FindResource(playing ? "IcPause" : "IcPlay");
            AutomationProperties.SetName(PlayToggle, playing ? "Tạm dừng" : preview ? "Phát xem trước thứ tự" : "Phát mô phỏng");
        }
        finally { _movingTimeline = false; }
    }

    private void TimelineChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_movingTimeline || _syncing) return;
        if (_showingPreview) Technology.OrderSelector.Seek((int)Math.Round(e.NewValue));
        else Technology.Seek(e.NewValue);
    }

    private void SpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Technology != null) Technology.SpeedIndex = Speed.SelectedIndex;
    }

    private void TogglePlayback()
    {
        if (_showingPreview) Technology.OrderSelector.TogglePlayback();
        else Technology.TogglePlayback();
    }

    private void Step(bool forward)
    {
        if (_showingPreview) Technology.OrderSelector.Seek((int)Timeline.Value + (forward ? 1 : -1));
        else Technology.Step(forward);
    }

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (_showingPreview) Technology.OrderSelector.Seek(0);
        else Technology.Seek(0);
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => Step(false);
    private void Next_Click(object sender, RoutedEventArgs e) => Step(true);
    private void Play_Click(object sender, RoutedEventArgs e) => TogglePlayback();
    private void ApplyPreview_Click(object sender, RoutedEventArgs e) => Technology.ApplyPreview();
    private void DiscardPreview_Click(object sender, RoutedEventArgs e) => Technology.DiscardOrderPreview();
}
