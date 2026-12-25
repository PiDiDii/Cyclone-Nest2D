using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamTools
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(32) };
    private readonly Stopwatch _clock = new();
    private static readonly double[] Rates = [0.5, 1, 2, 5, 10];
    private bool _rendering;
    public event EventHandler? FrameChanged;

    internal void Stop()
    {
        _timer.Stop();
        _clock.Reset();
        Play.Content = "Phát";
    }

    private void SetupPlayback(CamEditor editor)
    {
        var sim = editor.Simulation;
        Distances.Text = $"Cắt {sim.CutLength:0.##} mm · Khắc {sim.MarkLength:0.##} mm\n" +
            $"Chạy không {sim.TravelLength:0.##} mm · Giữ phôi {sim.JointLength:0.##} mm\n" +
            $"Trong đó cắt chung {sim.SharedLength:0.##} mm";
        PlayNotice.Text = editor.Review().FirstOrDefault() ?? "Tốc độ phát minh họa. Chưa tính thời gian máy.";
        PlayPanel.IsEnabled = sim.Moves.Count > 0;
        DisplayFrame(sim);
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_timer.IsEnabled) { Stop(); return; }
        if (_editor is not { Tool: CamTool.Simulation } editor) return;
        if (editor.Simulation.Progress >= 1) editor.Simulation.Seek(0);
        Play.Content = "Tạm dừng";
        _clock.Restart();
        _timer.Start();
    }

    private void Advance(object? sender, EventArgs e)
    {
        if (_editor is not { Tool: CamTool.Simulation } editor || !IsVisible) { Stop(); return; }
        var sim = editor.Simulation;
        double elapsed = Math.Min(_clock.Elapsed.TotalSeconds, .15);
        _clock.Restart();
        sim.Seek(sim.Progress + 50 * elapsed * Rates[Math.Max(0, Speed.SelectedIndex)] / sim.Length);
        DisplayFrame(sim);
        if (sim.Progress >= 1) Stop();
    }

    private void DisplayFrame(CamSimulation sim)
    {
        if (sim.Current is not { } move || _editor == null) return;
        string state = move.Kind switch
        {
            CamMotion.Travel => "Chạy không · Tắt tia",
            CamMotion.Mark => "Khắc",
            CamMotion.Joint => "Giữ phôi · Tắt tia",
            CamMotion.LeadIn => "Râu vào",
            CamMotion.LeadOut => "Râu ra",
            CamMotion.Shared => "Cắt chung",
            _ => "Cắt"
        };
        int number = _editor.PathNumbers[move.PathId];
        _editor.TrackPlayback(number - 1);
        Motion.Text = $"{(sim.Progress == 1 ? "Hoàn tất" : state)} · {number}/{_editor.Paths.Count} · {_editor.Paths[number - 1].PartLabel}";
        Coordinate.Text = $"{sim.Progress:P1}     X {sim.Position.X:0.##}   Y {sim.Position.Y:0.##} mm";
        _rendering = true;
        try { Timeline.Value = sim.Progress; }
        finally { _rendering = false; }
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TimelineChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_rendering && !_syncing) Navigate(sim => sim.Seek(e.NewValue));
    }

    private void Navigate(Action<CamSimulation> action)
    {
        if (_editor is not { Tool: CamTool.Simulation } editor) return;
        Stop();
        action(editor.Simulation);
        DisplayFrame(editor.Simulation);
    }

    private void Home_Click(object sender, RoutedEventArgs e) => Navigate(sim => sim.Seek(0));
    private void Previous_Click(object sender, RoutedEventArgs e) => Navigate(sim => sim.Step(false));
    private void Next_Click(object sender, RoutedEventArgs e) => Navigate(sim => sim.Step(true));
}
