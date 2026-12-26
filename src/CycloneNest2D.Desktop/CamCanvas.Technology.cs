using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public sealed partial class CamCanvas
{
    private static readonly Brush JointBrush = ColorBrush("#EB801C");
    private static readonly Brush SharedBrush = ColorBrush("#039BB5");
    private static readonly Brush TravelBrush = ColorBrush("#E45485");
    private static readonly Brush LeadOnLight = ColorBrush("#763BD0");
    private static readonly Brush LeadOnDark = ColorBrush("#C395FF");
    private static Brush LeadBrush(Palette colors) => colors == Light ? LeadOnLight : LeadOnDark;

    private readonly List<(CamPath Path, int Index, Point Center)> _handles = [];
    private (CamPath Path, int Index, Point Pressed)? _dragJoint;
    private CamEdge? _hoverEdge;

    private void DrawTechnology(DrawingContext dc, Palette colors, CamEditor editor)
    {
        _handles.Clear();
        if (editor.Edits.Values.Any(edit => edit.LeadIn != null || edit.LeadOut != null || edit.Joints?.Count > 0))
        {
            // Use the same split spans as playback, even when a gap wraps around the original seam.
            var lead = new Pen(LeadBrush(colors), 2.2);
            var blank = new Pen(colors.Sheet, 4);
            var gap = new Pen(JointBrush, 2.3) { DashStyle = DashStyles.Dot };
            var moves = _orderPreview?.Technology ?? editor.Simulation.Moves;
            for (int i = 0; i < moves.Count; i++)
            {
                var move = moves[i];
                if (move.Kind is not (CamMotion.LeadIn or CamMotion.LeadOut or CamMotion.Joint)) continue;
                var a = Screen(move.From);
                var b = Screen(move.To);
                if (move.Kind == CamMotion.Joint)
                {
                    dc.DrawLine(blank, a, b);
                    dc.DrawLine(gap, a, b);
                    continue;
                }
                dc.DrawLine(lead, a, b);
                if (move.Kind == CamMotion.LeadIn && (i == 0 || moves[i - 1].Kind != move.Kind || moves[i - 1].PathId != move.PathId))
                    dc.DrawEllipse(colors.Sheet, lead, a, 3, 3);
                if (move.Kind == CamMotion.LeadOut && (i == moves.Count - 1 || moves[i + 1].Kind != move.Kind || moves[i + 1].PathId != move.PathId))
                    dc.DrawRectangle(lead.Brush, null, new Rect(b.X - 2.5, b.Y - 2.5, 5, 5));
            }
            DrawJoints(dc, colors, editor);
        }
        DrawEdges(dc, colors, editor);
    }

    private void DrawJoints(DrawingContext dc, Palette colors, CamEditor editor)
    {
        bool editing = editor.Tool == CamTool.Joints;
        var outline = new Pen(colors.Sheet, 1.4);
        var focus = new Pen(colors.Selected, 2);
        var frame = new Rect(RenderSize);
        frame.Inflate(8, 8);
        var visible = VisibleBounds;
        visible.Inflate(8 / _scale, 8 / _scale);
        foreach (var path in editor.Paths)
        {
            if (editor.Edits[path.Id].Joints is not { Count: > 0 } joints ||
                !visible.IntersectsWith(_lines[path].Bounds)) continue;
            bool current = editing && path == editor.Selected;
            double radius = current ? 4.5 : 3;
            for (int index = 0; index < joints.Count; index++)
            {
                var point = Screen(CamGeometry.PointAt(path, joints[index].Fraction));
                if (!frame.Contains(point)) continue;
                if (editing) _handles.Add((path, index, point));
                if (current && index == editor.SelectedJoint)
                    dc.DrawEllipse(colors.Sheet, focus, point, 7, 7);
                dc.DrawEllipse(JointBrush, outline, point, radius, radius);
            }
        }
    }

    private void DrawEdges(DrawingContext dc, Palette colors, CamEditor editor)
    {
        bool editing = editor.Tool == CamTool.Edges;
        if (editing)
        {
            var candidate = new Pen(SharedBrush, 3.2) { DashStyle = DashStyles.Dash };
            foreach (var edge in editor.Edges)
                dc.DrawLine(candidate, Screen(edge.Start), Screen(edge.End));
        }
        var shared = new Pen(SharedBrush, 3.3);
        foreach (var edge in editor.EnabledEdges)
            dc.DrawLine(shared, Screen(edge.Start), Screen(edge.End));
        if (!editing || editor.SelectedEdge is not { } current) return;
        var focus = new Pen(colors.Selected, 2);
        var a = Screen(current.Start);
        var b = Screen(current.End);
        var offset = b - a;
        if (offset.Length == 0) return;
        offset.Normalize();
        var side = new Vector(-offset.Y, offset.X) * 4;
        dc.DrawLine(focus, a + side, b + side);
        dc.DrawLine(focus, a - side, b - side);
        dc.DrawEllipse(colors.Sheet, focus, a, 4, 4);
        dc.DrawEllipse(colors.Sheet, focus, b, 4, 4);
    }

    private (CamPath Path, int Index, Point Center)? NearestJoint(Point point)
    {
        (CamPath Path, int Index, Point Center)? found = null;
        double best = 8 * 8;
        foreach (var handle in _handles)
        {
            double distance = (point - handle.Center).LengthSquared;
            if (distance > best) continue;
            best = distance;
            found = handle;
        }
        return found;
    }

    private CamEdge? NearestEdge(CamEditor editor, Point point)
    {
        CamEdge? found = null;
        double best = 8 * 8;
        foreach (var edge in editor.Edges)
        {
            var start = Screen(edge.Start);
            var direction = Screen(edge.End) - start;
            if (direction.LengthSquared == 0) continue;
            double t = Math.Clamp(Vector.Multiply(point - start, direction) / direction.LengthSquared, 0, 1);
            double distance = (point - start - t * direction).LengthSquared;
            if (distance > best) continue;
            best = distance;
            found = edge;
        }
        return found;
    }

    private bool HandleTechnologyClick(MouseButtonEventArgs e, CamEditor editor, Point point)
    {
        if (editor.Tool == CamTool.Edges && e.ChangedButton == MouseButton.Left &&
            NearestEdge(editor, point) is { } edge)
        {
            editor.SelectedEdge = edge;
            return true;
        }
        if (editor.Tool != CamTool.Joints || NearestJoint(point) is not { } hit) return false;
        editor.Selected = hit.Path;
        editor.SelectedJoint = hit.Index;
        if (e.ChangedButton == MouseButton.Right)
            editor.RemoveJoint(hit.Index);
        else if (CaptureMouse())
        {
            _dragJoint = (hit.Path, hit.Index, point);
            Cursor = Cursors.SizeAll;
        }
        return true;
    }

    private bool HandleTechnologyHover(CamEditor editor, Point point)
    {
        if (_dragJoint is { } drag)
        {
            var fraction = ProjectDrag(drag.Path, point);
            _snap = fraction.HasValue ? Screen(CamGeometry.PointAt(drag.Path, fraction.Value)) : null;
            Cursor = fraction.HasValue ? Cursors.SizeAll : Cursors.No;
        }
        else if (editor.Tool == CamTool.Joints && NearestJoint(point) != null)
        {
            _snap = null;
            Cursor = Cursors.SizeAll;
        }
        else if (editor.Tool == CamTool.Edges && NearestEdge(editor, point) is { } edge)
        {
            _hoverEdge = edge;
            Cursor = Cursors.Hand;
        }
        else return false;
        _hover = null;
        InvalidateVisual();
        return true;
    }

    private double? ProjectDrag(CamPath path, Point point)
    {
        if (!new Rect(RenderSize).Contains(point)) return null;
        var world = World(point);
        var hit = CamGeometry.Project(path, world.X, world.Y);
        return hit.Distance * _scale <= 14 ? hit.Fraction : null;
    }

    private void DropJoint(Point point)
    {
        // Commit once at mouse-up. Esc, lost capture or releasing far from the path cancels the edit.
        var drag = _dragJoint;
        ReleaseMouseCapture();
        if (drag is not { } hit || _editor == null || (point - hit.Pressed).Length < 3) return;
        if (ProjectDrag(hit.Path, point) is { } fraction)
            _editor.MoveJoint(hit.Index, fraction);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _dragJoint != null)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
