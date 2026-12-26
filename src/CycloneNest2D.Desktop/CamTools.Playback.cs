using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamTools
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(32) };
    private readonly Stopwatch _clock = new();
    private static readonly double[] Rates = [0.5, 1, 2, 5, 10];
    internal int SpeedIndex { get; set; } = 1;
    internal bool IsPlaying => _timer.IsEnabled;
    public event EventHandler? FrameChanged;

    internal void Stop()
    {
        OrderSelector.Pause();
        if (!_timer.IsEnabled) return;
        _timer.Stop();
        _clock.Reset();
        Play.Content = "Phát mô phỏng";
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetupPlayback(CamEditor editor)
    {
        var sim = editor.Simulation;
        var counts = CamStatistics.From(editor);
        int remaining = editor.Edges.Count - editor.EnabledEdges.Count;
        SimCut.Text = $"{sim.CutLength:N2} mm";
        SimMark.Text = $"{sim.MarkLength:N2} mm";
        SimTravel.Text = $"{sim.TravelLength:N2} mm";
        SimJoints.Text = $"{sim.JointLength:N2} mm";
        SimShared.Text = $"{sim.SharedLength:N2} mm";
        SimJointsCheck.Text = $"{counts.Joints} điểm giữ phôi";
        SimLeadsCheck.Text = $"{counts.Leads} râu";
        SimEdgesCheck.Text = remaining > 0 ? $"Còn {remaining} cạnh chưa ghép" : $"{editor.EnabledEdges.Count} cạnh đã ghép";
        SimEdgesCheck.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
            remaining > 0 ? "WarningBadgeTextBrush" : "TextPrimaryBrush");
        PlayNotice.Text = editor.Review().FirstOrDefault() ?? "Mô phỏng theo đường gốc. Tốc độ phát minh họa, chưa tính thời gian máy.";
        PlayCount.Text = $"{editor.Paths.Count} đường";
        Play.IsEnabled = sim.Moves.Count > 0;
        if (!Play.IsEnabled)
        {
            Motion.Text = "Không có đường để mô phỏng.";
            Coordinate.Text = "";
            FrameChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        DisplayFrame(sim);
    }

    private void Play_Click(object sender, RoutedEventArgs e) => TogglePlayback();

    internal void TogglePlayback()
    {
        if (_timer.IsEnabled) { Stop(); return; }
        if (_editor is not { Tool: CamTool.Simulation } editor || editor.Simulation.Moves.Count == 0) return;
        if (editor.Simulation.Progress >= 1) editor.Simulation.Seek(0);
        Play.Content = "Tạm dừng";
        _clock.Restart();
        _timer.Start();
        DisplayFrame(editor.Simulation);
    }

    private void Advance(object? sender, EventArgs e)
    {
        if (_editor is not { Tool: CamTool.Simulation } editor || !IsLoaded) { Stop(); return; }
        var sim = editor.Simulation;
        double elapsed = Math.Min(_clock.Elapsed.TotalSeconds, .15);
        _clock.Restart();
        sim.Seek(sim.Progress + 50 * elapsed * Rates[Math.Clamp(SpeedIndex, 0, Rates.Length - 1)] / sim.Length);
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
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Navigate(Action<CamSimulation> action)
    {
        if (_editor is not { Tool: CamTool.Simulation } editor) return;
        Stop();
        action(editor.Simulation);
        DisplayFrame(editor.Simulation);
    }

    internal void Seek(double progress) => Navigate(sim => sim.Seek(progress));
    internal void Step(bool forward) => Navigate(sim => sim.Step(forward));
    private void Home_Click(object sender, RoutedEventArgs e) => Seek(0);
}
