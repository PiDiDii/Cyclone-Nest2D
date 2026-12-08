using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using CycloneNest2D.Core;
using CycloneNest2D.UI;
using WpfRect = System.Windows.Rect;

namespace CycloneNest2D.Desktop;

/// <summary>Vẽ trước hình học DXF của chi tiết đang chọn trong tab Part.</summary>
public sealed class PartPreviewView : FrameworkElement
{
    private double _zoom = 1;
    private Vector _pan;
    private DxfShape? _sourceShape;
    private DxfShape? _displayShape;
    private bool _flipped;
    private LoopSet? _contours;

    public static readonly DependencyProperty PartProperty = DependencyProperty.Register(
        nameof(Part), typeof(PartItem), typeof(PartPreviewView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnPartChanged));

    public PartItem? Part { get => (PartItem?)GetValue(PartProperty); set => SetValue(PartProperty, value); }
    public bool ShowTemplateDimensions { get; set; }

    public PartPreviewView()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public void ZoomToFit()
    {
        _zoom = 1;
        _pan = new Vector();
        InvalidateVisual();
    }

    public void ZoomBy(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0) return;
        _zoom = Math.Clamp(_zoom * factor, 0.12, 24);
        InvalidateVisual();
    }

    protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta == 0) return;
        double next = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15 : 1 / 1.15), 0.12, 24);
        Vector fromCenter = e.GetPosition(this) - new Point(ActualWidth / 2, ActualHeight / 2);
        _pan = fromCenter - (fromCenter - _pan) * (next / _zoom);
        _zoom = next;
        InvalidateVisual();
        e.Handled = true;
    }

    private static void OnPartChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (PartPreviewView)d;
        if (e.OldValue is PartItem oldPart) oldPart.Changed -= view.OnGeometryChanged;
        if (e.NewValue is PartItem newPart) newPart.Changed += view.OnGeometryChanged;
        view._zoom = 1;
        view._pan = new Vector();
        view.InvalidateVisual();
    }

    private void OnGeometryChanged(PartItem _) => Dispatcher.Invoke(InvalidateVisual);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(ThemePalette.Brush("ThumbBgBrush", Color.FromRgb(247, 250, 253)), null, new WpfRect(0, 0, ActualWidth, ActualHeight));
        var part = Part;
        if (part == null || part.Width <= 0 || part.Height <= 0)
        {
            DrawHint(dc, "Chọn một chi tiết hợp lệ để xem trước");
            return;
        }

        bool annotated = ShowTemplateDimensions && part.IsTemplate && ActualWidth >= 180 && ActualHeight >= 110;
        double pad = Math.Clamp(Math.Min(ActualWidth, ActualHeight) * 0.08, 2, 22);
        double horizontalPadding = annotated ? 56 : pad;
        double verticalPadding = annotated ? 32 : pad;
        double scale = Math.Min(Math.Max(1, ActualWidth - 2 * horizontalPadding) / part.Width,
            Math.Max(1, ActualHeight - 2 * verticalPadding) / part.Height) * _zoom;
        double drawW = part.Width * scale, drawH = part.Height * scale;
        double ox = (ActualWidth - drawW) / 2 + _pan.X, oy = (ActualHeight - drawH) / 2 + _pan.Y;
        var baseColor = (Color)ColorConverter.ConvertFromString(PreviewScene.Palette[PreviewScene.ColorIndexForName(part.Name)]);
        var outline = ThemePalette.IsDark
            ? ThemePalette.Brush("TextPrimaryBrush", Colors.White)
            : new SolidColorBrush(baseColor);
        var pen = new Pen(outline, ActualWidth < 90 || ActualHeight < 60 ? 0.85 : 1.7);
        pen.Freeze();

        Point Map(double x, double y) => new(ox + (x - (part.Geometry?.MinX ?? 0)) * scale,
            oy + drawH - (y - (part.Geometry?.MinY ?? 0)) * scale);

        var source = part.Geometry;
        if (!ReferenceEquals(source, _sourceShape) || _flipped != part.Flip)
        {
            _sourceShape = source;
            _flipped = part.Flip;
            _displayShape = source != null && _flipped ? ShapeOps.MirrorHorizontal(source) : source;
            _contours = _displayShape == null ? null : ShapeOps.Build(_displayShape);
        }
        var shape = _displayShape;
        if (shape == null)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xB4, baseColor.R, baseColor.G, baseColor.B)), pen, new WpfRect(ox, oy, drawW, drawH));
            if (ActualWidth >= 140 && ActualHeight >= 80) DrawDimension(dc, part, ox, oy, drawW, drawH);
            return;
        }

        var contours = _contours!;
        if (contours.Loops.Count > 0)
        {
            var filled = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var context = filled.Open())
            {
                foreach (var (xs, ys) in contours.Loops)
                {
                    if (xs.Length < 3) continue;
                    context.BeginFigure(Map(xs[0], ys[0]), true, true);
                    var points = new List<Point>(xs.Length - 1);
                    for (int i = 1; i < xs.Length; i++) points.Add(Map(xs[i], ys[i]));
                    context.PolyLineTo(points, true, false);
                }
            }
            filled.Freeze();
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0xB4, baseColor.R, baseColor.G, baseColor.B)), null, filled);
        }

        DrawSegments(shape.Segments, pen);
        if (shape.MarkSegments.Count > 0)
        {
            Point origin = Map(0, 0);
            var markPen = ThemePalette.Pen("MarkStrokeBrush", Colors.SaddleBrown, 1.2 / scale);
            markPen.DashStyle = DashStyles.Dash;
            dc.PushTransform(new MatrixTransform(scale, 0, 0, -scale, origin.X, origin.Y));
            dc.DrawGeometry(null, markPen, MarkDrawing.Build(shape.MarkSegments));
            dc.Pop();
        }
        if (annotated) DrawTemplateDimensions(dc, part, ox, oy, drawW, drawH);
        else if (ActualWidth >= 140 && ActualHeight >= 80) DrawDimension(dc, part, ox, oy, drawW, drawH);
        foreach (var text in shape.Texts)
            DrawTextEntity(dc, text, Map, scale);

        void DrawSegments(IEnumerable<Seg> segments, Pen stroke)
        {
            foreach (var seg in segments)
            {
                switch (seg)
                {
                    case LineSeg line:
                        dc.DrawLine(stroke, Map(line.X1, line.Y1), Map(line.X2, line.Y2));
                        break;
                    case CircleSeg circle:
                        dc.DrawEllipse(null, stroke, Map(circle.Cx, circle.Cy), circle.R * scale, circle.R * scale);
                        break;
                    case ArcSeg arc:
                        {
                            int steps = Math.Clamp((int)Math.Ceiling(Math.Abs(arc.SweepRad) * Math.Max(arc.R * scale, 1) / 3), 8, 240);
                            Point previous = Map(arc.Cx + arc.R * Math.Cos(arc.StartRad), arc.Cy + arc.R * Math.Sin(arc.StartRad));
                            for (int i = 1; i <= steps; i++)
                            {
                                double a = arc.StartRad + arc.SweepRad * i / steps;
                                Point current = Map(arc.Cx + arc.R * Math.Cos(a), arc.Cy + arc.R * Math.Sin(a));
                                dc.DrawLine(stroke, previous, current);
                                previous = current;
                            }
                            break;
                        }
                }
            }
        }
    }

    private void DrawTextEntity(DrawingContext dc, DxfTextEntity entity, Func<double, double, Point> map, double scale)
    {
        string content = FormatText(entity.Content);
        if (string.IsNullOrWhiteSpace(content)) return;

        double fontSize = Math.Clamp(Math.Abs(entity.Height * scale), 5, 48);
        var formatted = new FormattedText(content, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, ThemePalette.AppTypeface, fontSize,
            ThemePalette.Brush("TextPrimaryBrush", Color.FromRgb(37, 52, 69)),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (entity.Type == "MTEXT" && entity.Width > 0)
            formatted.MaxTextWidth = Math.Max(fontSize, entity.Width * scale);

        Point anchor = map(entity.AnchorX, entity.AnchorY);
        double x = anchor.X;
        double y = anchor.Y - formatted.Baseline;
        if (entity.Type == "MTEXT")
        {
            int attachment = Math.Clamp(entity.Attachment, 1, 9) - 1;
            int column = attachment % 3;
            int row = attachment / 3;
            x -= column switch { 1 => formatted.Width / 2, 2 => formatted.Width, _ => 0 };
            y = anchor.Y - (row switch
            {
                0 => formatted.Height,
                1 => formatted.Height / 2,
                _ => 0
            });
        }
        else
        {
            x -= entity.HorizontalAlignment switch
            {
                1 or 3 or 4 => formatted.Width / 2,
                2 => formatted.Width,
                _ => 0
            };
            y = entity.VerticalAlignment switch
            {
                1 => anchor.Y - formatted.Height,
                2 => anchor.Y - formatted.Height / 2,
                3 => anchor.Y,
                _ => anchor.Y - formatted.Baseline
            };
        }

        dc.PushTransform(new RotateTransform(-entity.Rotation, anchor.X, anchor.Y));
        dc.DrawText(formatted, new Point(x, y));
        dc.Pop();
    }

    private static string FormatText(string content)
    {
        string text = Regex.Replace(content, @"\\U\+([0-9A-Fa-f]{4,8})", match =>
        {
            if (!int.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out int codePoint) ||
                !Rune.IsValid(codePoint))
                return "";
            return char.ConvertFromUtf32(codePoint);
        });
        text = text.Replace("\\P", "\n", StringComparison.Ordinal)
            .Replace("\\~", " ", StringComparison.Ordinal)
            .Replace("\\{", "{", StringComparison.Ordinal)
            .Replace("\\}", "}", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);
        text = Regex.Replace(text, @"\\S([^;]*);", "$1");
        text = Regex.Replace(text, @"\\[fFhHwWtTqQcCaA][^;]*;", "");
        text = Regex.Replace(text, @"\\[LlOoKk]", "");
        return text.Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal);
    }

    private void DrawDimension(DrawingContext dc, PartItem part, double x, double y, double w, double h)
    {
        var text = new FormattedText($"{part.Width:0.##} × {part.Height:0.##} mm",
            System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            ThemePalette.AppTypeface, 12, ThemePalette.Brush("TextSecondaryBrush", Color.FromRgb(82, 101, 122)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(Math.Max(4, (ActualWidth - text.Width) / 2), Math.Max(3, ActualHeight - text.Height - 4)));
    }

    private void DrawTemplateDimensions(DrawingContext dc, PartItem part, double x, double y, double width, double height)
    {
        var ink = ThemePalette.Brush("TextPrimaryBrush", Colors.Black);
        var paper = ThemePalette.Brush("ThumbBgBrush", Colors.White);
        var line = new Pen(ink, 1);
        void Label(string label, double cx, double cy)
        {
            var text = new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                ThemePalette.AppTypeface, 12, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var origin = new Point(cx - text.Width / 2, cy - text.Height / 2);
            dc.DrawRectangle(paper, null, new WpfRect(origin.X - 3, origin.Y, text.Width + 6, text.Height));
            dc.DrawText(text, origin);
        }
        void Horizontal(double start, double end, double at)
        {
            dc.DrawLine(line, new Point(start, at), new Point(end, at));
            dc.DrawLine(line, new Point(start, at - 4), new Point(start, at + 4));
            dc.DrawLine(line, new Point(end, at - 4), new Point(end, at + 4));
        }

        double center = x + width / 2;
        Horizontal(x, x + width, y + height + 9);
        Label($"a = {(part.TemplateUsesDiameter ? part.TemplateSize : part.Width):0.##}", center, y + height + 21);
        if (!part.TemplateUsesDiameter)
        {
            double right = x + width + 9;
            dc.DrawLine(line, new Point(right, y), new Point(right, y + height));
            dc.DrawLine(line, new Point(right - 4, y), new Point(right + 4, y));
            dc.DrawLine(line, new Point(right - 4, y + height), new Point(right + 4, y + height));
            Label($"b = {part.Height:0.##}", right + 23, y + height / 2);
        }
        if (part.TemplateShape == StandardPartShape.Polygon)
            Label($"n = {part.TemplateSides}", center, y - 12);
        if (part.TemplateShape is StandardPartShape.Trapezoid or StandardPartShape.Ring)
        {
            bool ring = part.TemplateShape == StandardPartShape.Ring;
            double halfDetail = width * part.TemplateRatio / 2;
            double at = ring ? y + height / 2 : y - 8;
            Horizontal(center - halfDetail, center + halfDetail, at);
            double size = (ring ? part.TemplateSize : part.Width) * part.TemplateRatio;
            Label(ring ? $"b = {size:0.##}" : $"c = {size:0.##}", center, at - 12);
        }
    }

    private void DrawHint(DrawingContext dc, string message)
    {
        var text = new FormattedText(message, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            ThemePalette.AppTypeface, 12.5, ThemePalette.Brush("TextMutedBrush", Color.FromRgb(120, 144, 168)), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(Math.Max(8, (ActualWidth - text.Width) / 2), Math.Max(8, (ActualHeight - text.Height) / 2)));
    }
}
