using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

/// <summary>Khung xem đường gia công. Gốc tấm dưới trái, tọa độ mô hình tính bằng mm.</summary>
public sealed partial class CamCanvas : FrameworkElement
{
    private enum View { Parts, Sheet, Selection, Free }

    private sealed record Palette(Brush Outside, Brush Sheet, Brush Dot, Brush Edge, Brush Text,
        Brush Cut, Brush Mark, Brush Selected, Brush Start, Brush Tint, Brush BadgeText);

    private static readonly Palette Light = new(
        ColorBrush("#EDF2FA"), ColorBrush("#FBFDFF"), ColorBrush("#D6E1EE"), ColorBrush("#8FA7C2"),
        ColorBrush("#455F7F"), ColorBrush("#335982"), ColorBrush("#A86418"), ColorBrush("#174DC8"),
        ColorBrush("#00836C"), ColorBrush("#103365A0"), Brushes.White);
    private static readonly Palette Dim = new(
        ColorBrush("#0B1521"), ColorBrush("#121E2C"), ColorBrush("#2A4056"), ColorBrush("#55738A"),
        ColorBrush("#A6C1DD"), ColorBrush("#B4D7FF"), ColorBrush("#FFD16E"), ColorBrush("#81B6FF"),
        ColorBrush("#48EAB4"), ColorBrush("#15B4D7FF"), Brushes.Black);
    private static readonly Palette Night = new(
        ColorBrush("#090D11"), ColorBrush("#101419"), ColorBrush("#2A353E"), ColorBrush("#526373"),
        ColorBrush("#ADC0CC"), ColorBrush("#D1E149"), ColorBrush("#74BFFF"), ColorBrush("#FFFF54"),
        ColorBrush("#40EBB7"), ColorBrush("#0CD1E149"), Brushes.Black);

    private static Brush ColorBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    // Cache bounds alongside each frozen path. Pointer movement should only
    // visit the points of paths close enough to be picked.
    private readonly Dictionary<CamPath, (StreamGeometry Shape, Rect Bounds)> _lines =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, GeometryGroup> _parts = [];
    private CamEditor? _editor;
    private CamPath? _hover;
    private Point? _snap, _pan;
    private Rect _bounds;
    private View _fit = View.Parts;
    private Point _origin;
    private double _scale = 1;
    private bool _dark;
    private DrawingGroup? _background;
    private Palette? _palette;
    private double _dpi;

    public CamCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        SizeChanged += (_, _) => Fit(_fit);
        Unloaded += (_, _) =>
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            ClearHover();
        };
    }

    public bool Dark
    {
        get => _dark;
        set { _dark = value; InvalidateVisual(); }
    }

    private Palette ColorsForView => Dark ? Night : ThemePalette.IsDark ? Dim : Light;
    internal (Brush Cut, Brush Mark, Brush Start, Brush Sheet, Brush Text) Legend =>
        (ColorsForView.Cut, ColorsForView.Mark, ColorsForView.Start, ColorsForView.Sheet, ColorsForView.Text);

    public CamEditor? Editor
    {
        get => _editor;
        set
        {
            if (ReferenceEquals(value, _editor)) return;
            if (_editor != null) PropertyChangedEventManager.RemoveHandler(_editor, EditorChanged, string.Empty);
            if (IsMouseCaptured) ReleaseMouseCapture();
            _playback = null;
            _editor = value;
            if (value != null) PropertyChangedEventManager.AddHandler(value, EditorChanged, string.Empty);
            BuildDrawing();
            FitParts();
        }
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_editor == null || !ReferenceEquals(sender, _editor)) return;
        if (e.PropertyName is nameof(CamEditor.Revision) or nameof(CamEditor.Tool))
        {
            _playback = null;
            _played.Clear();
            _handles.Clear();
        }
        if (_dragJoint != null && e.PropertyName is nameof(CamEditor.Tool) or nameof(CamEditor.Selected)
            or nameof(CamEditor.Revision) or nameof(CamEditor.PickingStart))
            ReleaseMouseCapture();
        if (e.PropertyName is null or "" or nameof(CamEditor.Paths))
        {
            // Đổi thứ tự chỉ cập nhật số trên nhãn, tái sử dụng đường hình học.
            if (_lines.Count != _editor.Paths.Count || _editor.Paths.Any(path => !_lines.ContainsKey(path)))
                BuildDrawing();
        }
        if (e.PropertyName is null or "" or nameof(CamEditor.Paths) or nameof(CamEditor.Selected)
            or nameof(CamEditor.PickingStart) or nameof(CamEditor.Revision))
        {
            ClearHover();
            if (_editor.Tool is not (CamTool.Simulation or CamTool.Edges) &&
                _editor.Selected is { } selected && _lines.TryGetValue(selected, out var line) &&
                !VisibleBounds.IntersectsWith(line.Bounds))
                FocusSelection();
        }
        else if (e.PropertyName == nameof(CamEditor.Tool)) ClearHover();
        else if (e.PropertyName == nameof(CamEditor.SelectedEdge))
        {
            if (_editor.Tool == CamTool.Edges && _editor.SelectedEdge is { } edge)
            {
                var box = new Rect(Screen(edge.Start), Screen(edge.End));
                if (!new Rect(RenderSize).IntersectsWith(box))
                {
                    _origin += new Vector((ActualWidth - box.Width) / 2 - box.X, (ActualHeight - box.Height) / 2 - box.Y);
                    _fit = View.Free;
                    ViewChanged();
                }
            }
        }
        else if (e.PropertyName is not (nameof(CamEditor.ShowOrder) or nameof(CamEditor.SelectedJoint))) return;
        _background = null;
        InvalidateVisual();
    }

    private void BuildDrawing()
    {
        _bounds = Rect.Empty;
        _lines.Clear();
        _parts.Clear();
        if (_editor == null) return;
        foreach (var path in _editor.Paths)
        {
            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                var points = path.Points;
                ctx.BeginFigure(new Point(points[0].X, points[0].Y), path.IsClosed, path.IsClosed);
                for (int i = 1; i < points.Count; i++)
                    ctx.LineTo(new Point(points[i].X, points[i].Y), true, false);
            }
            line.Freeze();
            var bounds = line.Bounds;
            _lines.Add(path, (line, bounds));
            _bounds.Union(bounds);
            if (path.Kind == CamPathKind.Mark) continue;
            if (!_parts.TryGetValue(path.PartIndex, out var part))
                _parts[path.PartIndex] = part = new GeometryGroup { FillRule = FillRule.EvenOdd };
            part.Children.Add(line);
        }
        foreach (var part in _parts.Values) part.Freeze();
    }

    private Point Screen((double X, double Y) point) =>
        new(_origin.X + point.X * _scale, _origin.Y - point.Y * _scale);
    private Point World(Point point) =>
        new((point.X - _origin.X) / _scale, (_origin.Y - point.Y) / _scale);
    private Rect VisibleBounds => new(World(new Point()), World(new Point(ActualWidth, ActualHeight)));
    private MatrixTransform SheetTransform => new(_scale, 0, 0, -_scale, _origin.X, _origin.Y);

    public void FitParts() => Fit(View.Parts);
    public void FitSheet() => Fit(View.Sheet);
    public void FocusSelection() => Fit(View.Selection);
    public void ZoomBy(double factor) => ZoomAt(new Point(ActualWidth / 2, ActualHeight / 2), factor);

    private void Fit(View view)
    {
        _fit = view;
        if (_editor != null && view != View.Free && ActualWidth > 0 && ActualHeight > 0)
        {
            var box = view == View.Selection && _editor.Selected is { } selected &&
                _lines.TryGetValue(selected, out var path) ? path.Bounds : _bounds;
            if (view == View.Sheet || box.IsEmpty) box = new Rect(0, 0, _editor.Width, _editor.Height);
            double padding = Math.Min(44, Math.Min(ActualWidth, ActualHeight) * 0.12);
            _scale = Math.Clamp(Math.Min((ActualWidth - 2 * padding) / Math.Max(box.Width, 0.001),
                (ActualHeight - 2 * padding) / Math.Max(box.Height, 0.001)), 0.00001, 500);
            _origin = new Point(ActualWidth / 2 - (box.X + box.Width / 2) * _scale,
                ActualHeight / 2 + (box.Y + box.Height / 2) * _scale);
        }
        ViewChanged();
    }

    private void ZoomAt(Point anchor, double factor)
    {
        if (_editor == null || !double.IsFinite(factor) || factor <= 0) return;
        double next = Math.Clamp(_scale * factor, 0.00001, 500);
        _origin = anchor + (_origin - anchor) * (next / _scale);
        _fit = View.Free;
        _scale = next;
        ViewChanged();
    }

    private void ViewChanged()
    {
        _background = null;
        _played.Clear();
        _handles.Clear();
        ClearHover();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var colors = ColorsForView;
        if (_editor == null)
        {
            dc.DrawRectangle(colors.Outside, null, new Rect(RenderSize));
            return;
        }
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_background == null || _palette != colors || _dpi != dpi)
        {
            if (_palette != colors)
            {
                _played.Clear();
                _motionPens = null;
            }
            _dpi = dpi;
            var layer = new DrawingGroup();
            using (var drawing = layer.Open())
            {
                DrawSheet(drawing, colors, _editor);
                DrawPaths(drawing, colors, _editor);
                DrawTechnology(drawing, colors, _editor);
                if (_editor.ShowOrder) DrawOrder(drawing, colors, _editor);
                if (_editor.Tool != CamTool.Simulation && _editor.Selected is { } current)
                    DrawStart(drawing, colors, _editor, current);
            }
            layer.Freeze();
            _background = layer;
            _palette = colors;
        }
        dc.DrawDrawing(_background);
        if (_editor.Tool == CamTool.Simulation)
        {
            DrawSimulation(dc, colors, _editor.Simulation);
            return;
        }
        if (_hoverEdge != null)
            dc.DrawLine(new Pen(colors.Start, 3), Screen(_hoverEdge.Start), Screen(_hoverEdge.End));
        if (_hover != null && _hover != _editor.Selected && _lines.TryGetValue(_hover, out var line))
        {
            dc.PushTransform(SheetTransform);
            dc.DrawGeometry(null, Stroke(colors.Start, 2.6, _hover), line.Shape);
            dc.Pop();
        }
        if (_snap is { } snap)
            dc.DrawEllipse(_editor.PickingStart ? colors.Start : JointBrush, new Pen(colors.Sheet, 1.8), snap, 5, 5);
    }

    private FormattedText Label(string text, Brush color) => new(text, CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight, ThemePalette.AppTypeface, 12, color, _dpi);

    private void DrawSheet(DrawingContext dc, Palette colors, CamEditor editor)
    {
        var frame = new Rect(RenderSize);
        dc.DrawRectangle(colors.Outside, null, frame);
        var plate = new Rect(_origin, Screen((editor.Width, editor.Height)));
        dc.DrawRectangle(colors.Sheet, new Pen(colors.Edge, 1.2), plate);

        // Bước lưới 1, 2, 5 × 10ⁿ mm, luôn đi qua gốc phôi khi thu phóng.
        double mm = Math.Pow(10, Math.Floor(Math.Log10(16 / _scale)));
        mm *= mm * _scale >= 8 ? 2 : mm * _scale >= 3.2 ? 5 : 10;
        double step = mm * _scale;
        var grid = new DrawingBrush(new GeometryDrawing(colors.Dot, null,
            new EllipseGeometry(new Point(step / 2, step / 2), 0.95, 0.95)))
        {
            ViewboxUnits = BrushMappingMode.Absolute, ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, step, step),
            Viewport = new Rect(_origin.X % step - step / 2, _origin.Y % step - step / 2, step, step),
            TileMode = TileMode.Tile
        };
        dc.DrawRectangle(grid, null, frame);
        if (frame.Contains(_origin))
        {
            var axis = new Pen(colors.Text, 1.4);
            dc.DrawLine(axis, _origin, _origin + new Vector(30, 0));
            dc.DrawLine(axis, _origin, _origin + new Vector(0, -30));
            dc.DrawEllipse(colors.Text, null, _origin, 2.5, 2.5);
            double labelX = _origin.X < 17 ? 5 : -15;
            double labelY = _origin.Y + 19 > ActualHeight ? -19 : 3;
            if (_origin.X + 34 < ActualWidth)
                dc.DrawText(Label("X", colors.Text), _origin + new Vector(24, labelY));
            if (_origin.Y >= 36)
                dc.DrawText(Label("Y", colors.Text), _origin + new Vector(labelX, -36));
            dc.DrawText(Label("0", colors.Text), _origin + new Vector(labelX, labelY));
        }
        var size = Label($"{2 * mm:0.###} mm", colors.Text);
        var start = new Point(ActualWidth - 14 - size.Width - step * 2 - 8, ActualHeight - 17);
        var end = start + new Vector(step * 2, 0);
        if (start.X < 60 || ActualHeight < 80) return;
        var tick = new Pen(colors.Text, 1.2);
        dc.DrawLine(tick, start, end);
        for (int i = 0; i <= 2; i++)
        {
            var p = start + new Vector(step * i, 0);
            dc.DrawLine(tick, p - new Vector(0, 3), p + new Vector(0, 3));
        }
        dc.DrawText(size, end + new Vector(8, -size.Height / 2));
    }

    private Pen Stroke(Brush color, double thickness, CamPath? path = null) => new(color, thickness / _scale)
    {
        LineJoin = PenLineJoin.Round,
        DashStyle = path?.Kind == CamPathKind.Mark ? DashStyles.Dash : DashStyles.Solid
    };

    private void DrawPaths(DrawingContext dc, Palette colors, CamEditor editor)
    {
        var visible = VisibleBounds;
        dc.PushTransform(SheetTransform);
        bool simulating = editor.Tool == CamTool.Simulation;
        var cut = simulating ? Stroke(colors.Edge, 1.15) : Stroke(colors.Cut, 1.45);
        var mark = Stroke(colors.Mark, 1.7);
        mark.DashStyle = DashStyles.Dash;
        foreach (var part in _parts.Values)
            if (visible.IntersectsWith(part.Bounds))
                dc.DrawGeometry(colors.Tint, cut, part);
        foreach (var (path, line) in _lines)
            if (path.Kind == CamPathKind.Mark && visible.IntersectsWith(line.Bounds))
                dc.DrawGeometry(null, mark, line.Shape);
        if (!simulating && editor.Selected is { } selected && _lines.TryGetValue(selected, out var lineData))
        {
            if (_parts.TryGetValue(selected.PartIndex, out var part))
                dc.DrawGeometry(colors.Tint, null, part);
            dc.DrawGeometry(null, Stroke(colors.Selected, 2.9, selected), lineData.Shape);
        }
        dc.Pop();
    }

    private void DrawStart(DrawingContext dc, Palette colors, CamEditor editor, CamPath path)
    {
        double start = editor.StartOf(path), pixels = path.Length * _scale;
        Point Along(double fraction)
        {
            double f = start + (editor.Reversed(path) ? -fraction : fraction);
            return Screen(CamGeometry.PointAt(path, path.IsClosed ? f - Math.Floor(f) : Math.Clamp(f, 0, 1)));
        }
        var p = Along(0);
        dc.DrawEllipse(colors.Start, new Pen(colors.Sheet, 1.6), p, 5, 5);
        if (pixels < 35) return;
        double distance = Math.Min(25 / pixels, 0.28);
        var tip = Along(distance);
        var direction = tip - Along(distance * 0.65);
        if (direction.Length < 1) return;
        direction.Normalize();
        var side = new Vector(-direction.Y, direction.X) * 4;
        var pen = new Pen(colors.Start, 2.4);
        dc.DrawLine(pen, tip, tip - direction * 7 + side);
        dc.DrawLine(pen, tip, tip - direction * 7 - side);
    }

    private void DrawOrder(DrawingContext dc, Palette colors, CamEditor editor)
    {
        var frame = new Rect(RenderSize);
        var visible = VisibleBounds;
        var occupied = new Dictionary<(int X, int Y), Rect>();
        var labelWidth = Label(editor.Paths.Count.ToString(CultureInfo.InvariantCulture), colors.BadgeText).Width;
        double width = Math.Max(21, labelWidth + 10);
        var border = new Pen(colors.Sheet, 1);
        // Reserve space for the selection first, even if several paths start
        // at the same point. Keep the original order numbers when zoomed out.
        int selected = editor.Sequence - 1;
        for (int index = -1; index < editor.Paths.Count; index++)
        {
            if (index == selected) continue;
            int i = index < 0 ? selected : index;
            var path = editor.Paths[i];
            if (!visible.IntersectsWith(_lines[path].Bounds)) continue;
            var start = Screen(CamGeometry.PointAt(path, editor.StartOf(path)));
            if (!frame.Contains(start)) continue;
            double left = start.X + 8 + width <= frame.Right ? start.X + 8 : start.X - width - 8;
            var box = new Rect(left, start.Y >= 27 ? start.Y - 27 : start.Y + 7, width, 20);
            if (!frame.Contains(box) || !Reserve(box)) continue;
            var label = Label((i + 1).ToString(CultureInfo.InvariantCulture), colors.BadgeText);
            dc.DrawRoundedRectangle(i == selected && editor.Editing ? colors.Selected : colors.Cut, border, box, 6, 6);
            dc.DrawText(label, new Point(box.X + (box.Width - label.Width) / 2, box.Y + (box.Height - label.Height) / 2));
        }

        bool Reserve(Rect box)
        {
            box.Inflate(2, 2);
            int x = (int)Math.Floor(box.X / box.Width), y = (int)Math.Floor(box.Y / box.Height);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (occupied.TryGetValue((x + dx, y + dy), out var other) && box.IntersectsWith(other))
                        return false;
            occupied.Add((x, y), box);
            return true;
        }
    }

    private (CamPath? Path, double Fraction) FindNearest(Point point)
    {
        var p = World(point);
        double best = 8 / _scale, fraction = 0;
        CamPath? found = null;
        if (_editor?.PickingStart == true)
        {
            if (_editor.Selected is { } selected && _lines.TryGetValue(selected, out var line))
                Consider(selected, line.Bounds);
        }
        else
        {
            foreach (var (path, line) in _lines) Consider(path, line.Bounds);
        }
        return (found, fraction);

        void Consider(CamPath path, Rect box)
        {
            box.Inflate(best, best);
            if (!box.Contains(p)) return;
            var projection = CamGeometry.Project(path, p.X, p.Y);
            if (projection.Distance > best ||
                (projection.Distance == best && found != null && path != _editor?.Selected)) return;
            found = path;
            fraction = projection.Fraction;
            best = projection.Distance;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_dragJoint == null) ZoomAt(e.GetPosition(this), Math.Pow(1.18, e.Delta / 120.0));
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_editor == null || _pan != null || _dragJoint != null) return;
        var position = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle && CaptureMouse())
        {
            _pan = position;
            ClearHover();
            e.Handled = true;
        }
        else if (_editor.Tool != CamTool.Simulation && e.ChangedButton is MouseButton.Left or MouseButton.Right)
        {
            Focus();
            if (!_editor.PickingStart && HandleTechnologyClick(e, _editor, position))
            {
                e.Handled = true;
                return;
            }
            if (e.ChangedButton != MouseButton.Left) return;
            var (path, fraction) = FindNearest(position);
            if (path == null) return;
            if (_editor.PickingStart) _editor.SetStart(fraction);
            else if (_editor.Tool == CamTool.Joints && path == _editor.Selected && e.ClickCount == 1)
                _editor.AddJoint(fraction);
            else
            {
                _editor.Selected = path;
                if (e.ClickCount == 2) FocusSelection();
            }
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(this);
        if (_pan is { } last)
        {
            _origin += position - last;
            _pan = position;
            _fit = View.Free;
            ViewChanged();
            return;
        }
        if (_editor == null || _editor.Tool == CamTool.Simulation) return;
        if (!_editor.PickingStart && HandleTechnologyHover(_editor, position)) return;
        var (path, fraction) = FindNearest(position);
        bool adding = _editor.Tool == CamTool.Joints && path != null &&
            path == _editor.Selected && path.Kind != CamPathKind.Mark;
        if (path == _hover && !_editor.PickingStart && !adding && _hoverEdge == null &&
            _snap == null && Cursor != Cursors.SizeAll) return;
        _hover = path;
        _hoverEdge = null;
        _snap = path != null && (_editor.PickingStart || adding) ? Screen(CamGeometry.PointAt(path, fraction)) : null;
        Cursor = _editor.PickingStart || adding ? Cursors.Cross : path != null ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    private void ClearHover()
    {
        _hover = null;
        _hoverEdge = null;
        _snap = null;
        Cursor = _pan != null ? Cursors.SizeAll : _editor?.PickingStart == true ? Cursors.Cross : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ClearHover();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Left && _dragJoint != null)
        {
            DropJoint(e.GetPosition(this));
            e.Handled = true;
            return;
        }
        if (e.ChangedButton != MouseButton.Middle || _pan == null) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _pan = null;
        _dragJoint = null;
        ClearHover();
    }
}
