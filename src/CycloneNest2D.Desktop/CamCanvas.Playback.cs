using System.Windows;
using System.Windows.Media;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public sealed partial class CamCanvas
{
    private const int BlockSize = 256;
    private readonly List<DrawingGroup> _played = [];
    private CamSimulation? _playback;
    private Dictionary<CamMotion, Pen>? _motionPens;

    public void RefreshSimulation() => InvalidateVisual();

    private void DrawSimulation(DrawingContext dc, Palette colors, CamSimulation playback)
    {
        if (playback.Current is not { } current) return;
        if (!ReferenceEquals(_playback, playback))
        {
            _playback = playback;
            _played.Clear();
        }
        var pens = _motionPens ??= new()
        {
            [CamMotion.Cut] = new Pen(colors.Start, 2.9),
            [CamMotion.Shared] = new Pen(SharedBrush, 4.5),
            [CamMotion.Mark] = new Pen(colors.Mark, 3),
            [CamMotion.Travel] = new Pen(TravelBrush, 1.7) { DashStyle = DashStyles.Dash },
            [CamMotion.Joint] = new Pen(JointBrush, 3) { DashStyle = DashStyles.Dot },
            [CamMotion.LeadIn] = new Pen(LeadBrush(colors), 3),
            [CamMotion.LeadOut] = new Pen(LeadBrush(colors), 3)
        };

        // Keep completed blocks in retained WPF drawings. Only the tail changes on a
        // timer tick and seeking backwards reuses the same blocks.
        int blocks = playback.Index / BlockSize;
        for (int block = 0; block < blocks; block++)
        {
            if (block == _played.Count)
            {
                var group = new DrawingGroup();
                using (var layer = group.Open())
                {
                    for (int i = block * BlockSize; i < (block + 1) * BlockSize; i++)
                        DrawMove(layer, i, Screen(playback.Moves[i].To));
                }
                group.Freeze();
                _played.Add(group);
            }
            dc.DrawDrawing(_played[block]);
        }
        for (int i = blocks * BlockSize; i < playback.Index; i++)
            DrawMove(dc, i, Screen(playback.Moves[i].To));

        var head = Screen(playback.Position);
        if (current.Kind == CamMotion.Travel)
        {
            dc.PushOpacity(0.36);
            dc.DrawLine(pens[CamMotion.Travel], head, Screen(current.To));
            dc.Pop();
        }
        DrawMove(dc, playback.Index, head);

        var color = pens[current.Kind].Brush;
        var reticle = new Pen(color, 2);
        dc.DrawEllipse(null, new Pen(colors.Sheet, 5), head, 8, 8);
        dc.DrawEllipse(null, reticle, head, 8, 8);
        dc.DrawLine(reticle, head - new Vector(13, 0), head + new Vector(13, 0));
        dc.DrawLine(reticle, head - new Vector(0, 13), head + new Vector(0, 13));
        bool off = current.Kind is CamMotion.Joint or CamMotion.Travel || playback.Progress >= 1;
        dc.DrawEllipse(off ? colors.Sheet : color, reticle, head, 3, 3);

        void DrawMove(DrawingContext layer, int index, Point end)
        {
            var move = playback.Moves[index];
            var start = Screen(move.From);
            if (start != end) layer.DrawLine(pens[move.Kind], start, end);
            if (move.Kind is CamMotion.Mark or CamMotion.Joint or CamMotion.Travel) return;
            if (index == 0 || playback.Moves[index - 1].Kind is CamMotion.Travel or CamMotion.Mark)
                layer.DrawEllipse(colors.Sheet, pens[CamMotion.Cut], start, 3.2, 3.2);
        }
    }
}
