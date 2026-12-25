using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using CycloneNest2D.Core;
using CycloneNest2D.UI;
using PdfSharp.Drawing;
using static CycloneNest2D.Desktop.ReportDrawing;
using Rect = System.Windows.Rect;

namespace CycloneNest2D.Desktop;

internal static class ReportSheetDiagram
{
    // Only local Cut coordinates are shared. Changing zoom or moving a copy never invalidates
    // the contours, and reloading/replacing a DXF gives it a different cache key.
    private sealed record Contours(LoopSet Material, double[] HoleDiameters, double EdgeAngle);
    private static readonly ConditionalWeakTable<DxfShape,
        Dictionary<(bool Rotated, double Width, double Height), Contours>> Cache = new();

    private sealed record Part(int Id, string Name, Rect Bounds, double Scale, Contours? Cut)
    {
        public Point Map(double x, double y) => new(Bounds.Left + x * Scale, Bounds.Bottom - y * Scale);

        // Always test the original loops, even where the screen omits a subpixel hole.
        public bool Contains(Point p) => Cut == null ? Bounds.Contains(p) :
            Cut.Material.ContainsMaterial((p.X - Bounds.Left) / Scale, (Bounds.Bottom - p.Y) / Scale);

        public bool ContainsLocal(double x, double y) =>
            Cut == null || Cut.Material.ContainsMaterial(x / Scale, (Bounds.Height - y) / Scale);
    }

    public static XRect Draw(ReportDrawing d, NestingReportDocument report, NestingSheetSummary model,
        int sheetIndex, XRect box, PartLabelMode mode, bool compact)
    {
        var sheet = model.Sheet;
        double scale = Math.Min(box.Width / sheet.Width, box.Height / sheet.Height);
        double width = sheet.Width * scale, height = sheet.Height * scale;
        var plate = new XRect(box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height);
        d.Hatch(plate, compact ? 5.5 : 6.8);
        var pen = new XPen(Navy.Color, compact ? .55 : .63) { LineJoin = XLineJoin.Round };
        var parts = new List<Part>();
        foreach (var placement in sheet.Placements)
        {
            int id = report.PartIds[placement.PartName];
            var bounds = new Rect(plate.Left + placement.X * scale, plate.Bottom - (placement.Y + placement.Height) * scale,
                placement.Width * scale, placement.Height * scale);
            var part = new Part(id, placement.PartName, bounds, scale, LocalContours(placement));
            var path = CutPath(part, d.Preview);
            d.Graphics.DrawPath(pen, Tint(id), path);
            d.Selection?.Add(sheetIndex, id, path.Internals.WpfPath, contains: part.Contains);
            if (mode != PartLabelMode.None) parts.Add(part);
        }

        LabelSpace? freeSpace = null;
        double Measure(string text, double size) => d.Measure(text, size, true);
        foreach (var part in parts)
        {
            string id = part.Id.ToString("D2");
            string? name = mode == PartLabelMode.PartName ? part.Name : null;
            var label = ReportLabelLayout.FindInline(part.Bounds.Width, part.Bounds.Height, name, id,
                compact, part.Cut?.EdgeAngle ?? 0, Measure, part.Cut == null ? null : part.ContainsLocal);
            if (label is { } inline)
            {
                DrawLabel(d, part, inline, sheetIndex);
                continue;
            }

            freeSpace ??= new LabelSpace(plate, parts);
            if (!string.IsNullOrWhiteSpace(name) && Leader(d, part, name, plate, freeSpace, sheetIndex)) continue;
            if (Leader(d, part, id, plate, freeSpace, sheetIndex)) continue;
            OverlayId(d, part, id, sheetIndex);
        }
        d.Graphics.DrawRectangle(new XPen(Navy.Color, .86), plate);
        if (!compact) Dimensions(d, plate, sheet);
        return plate;
    }

    private static Contours? LocalContours(Placement p)
    {
        if (p.Shape is not { } shape) return null;
        var variants = Cache.GetOrCreateValue(shape);
        var key = (p.Rotated, p.Width, p.Height);
        lock (variants)
        {
            if (variants.TryGetValue(key, out var cached)) return cached;
            var segments = shape.Place(0, 0, p.Rotated).ToArray();
            var loops = ShapeOps.Build(segments, p.Width, p.Height);
            if (!loops.Reliable || loops.Area <= 0)
                throw new InvalidOperationException($"Không thể vẽ biên cắt kín của chi tiết {p.PartName}.");
            var contours = new Contours(loops, CircularHoles(segments, loops), ReportLabelLayout.LongestEdgeAngle(segments));
            variants.Add(key, contours);
            return contours;
        }
    }

    private static double[] CircularHoles(Seg[] segments, LoopSet loops)
    {
        var diameters = new double[loops.Loops.Count];
        if (loops.Loops.Count == 1) return diameters;
        // Match only complete circles from the DXF. Test just inside the first chord
        // to keep circular outer contours, including rings with a hole at the centre.
        var circles = new Dictionary<(double, double), (double X, double Y, double Radius)>();
        foreach (var segment in segments)
        {
            if (segment is CircleSeg c)
                circles[(c.Cx + c.R, c.Cy)] = (c.Cx, c.Cy, c.R);
            else if (segment is ArcSeg a && Math.Abs(a.SweepRad) >= Math.Tau - 1e-9)
                circles[(a.Cx + a.R * Math.Cos(a.StartRad), a.Cy + a.R * Math.Sin(a.StartRad))] = (a.Cx, a.Cy, a.R);
        }
        for (int i = 0; i < loops.Loops.Count; i++)
        {
            var (xs, ys) = loops.Loops[i];
            if (!circles.TryGetValue((xs[0], ys[0]), out var circle)) continue;
            double x = (xs[0] + xs[1]) / 2, y = (ys[0] + ys[1]) / 2;
            if (!loops.ContainsMaterial(x + (circle.X - x) * 1e-6, y + (circle.Y - y) * 1e-6) &&
                !loops.ContainsMaterial(circle.X, circle.Y))
                diameters[i] = 2 * circle.Radius;
        }
        return diameters;
    }

    private static XGraphicsPath CutPath(Part part, ReportPreviewDetail? preview)
    {
        var path = new XGraphicsPath { FillMode = XFillMode.Alternate };
        if (part.Cut is not { } cut)
        {
            var b = part.Bounds;
            path.AddRectangle(b.X, b.Y, b.Width, b.Height);
            return path;
        }

        for (int i = 0; i < cut.Material.Loops.Count; i++)
        {
            double diameter = cut.HoleDiameters[i];
            if (preview != null && diameter > 0 && !preview.ShowHole(diameter * part.Scale)) continue;
            var (xs, ys) = cut.Material.Loops[i];
            var points = new XPoint[xs.Length];
            for (int k = 0; k < points.Length; k++)
            {
                var p = part.Map(xs[k], ys[k]);
                points[k] = new XPoint(p.X, p.Y);
            }
            path.AddPolygon(points);
        }
        return path;
    }

    private static void DrawLabel(ReportDrawing d, Part part, ReportLabel label, int sheetIndex)
    {
        double x = part.Bounds.Left + label.X, y = part.Bounds.Top + label.Y;
        var area = new Rect(x - label.Width / 2, y - label.Height / 2, label.Width, label.Height);
        double diameter = Math.Min(3, Math.Min(area.Width, area.Height) * .4);
        var saved = label.Angle == 0 ? null : d.Graphics.Save();
        if (saved != null) d.Graphics.RotateAtTransform(label.Angle, new XPoint(x, y));
        d.Graphics.DrawRoundedRectangle(XBrushes.White, area.X, area.Y, area.Width, area.Height, diameter, diameter);
        if (label.Lines is { } lines)
        {
            double top = y - (lines.Length - 1) * label.LineSpacing / 2;
            for (int i = 0; i < lines.Length; i++)
                d.Text(lines[i], x, top + i * label.LineSpacing, label.FontSize, area.Width, true, Navy, XStringAlignment.Center);
        }
        else
            d.Text(label.Text, x, y, label.FontSize, area.Width, true, Navy, XStringAlignment.Center);
        if (saved != null) d.Graphics.Restore(saved);

        if (d.Selection == null) return;
        var hit = new RectangleGeometry(area, diameter / 2, diameter / 2);
        if (label.Angle != 0) hit.Transform = new RotateTransform(label.Angle, x, y);
        d.Selection.Add(sheetIndex, part.Id, hit, highlight: false);
    }

    // A very thin or irregular part in a tightly packed sheet can have no free callout
    // location. Keep its ID on the part or its own edge, never in the centre of a large void.
    private static void OverlayId(ReportDrawing d, Part part, string text, int sheetIndex)
    {
        var b = part.Bounds;
        var anchor = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
        if (!part.Contains(anchor)) anchor = NearestEdge(part, anchor);
        bool vertical = b.Height > b.Width;
        // Keep adjacent rows of tiny labels separate. Digit height is about 70% of an em.
        double breadth = Math.Min(b.Width, b.Height);
        double font = Math.Clamp(Math.Floor(breadth * 2 / .7) / 2, .5, 4.5);
        double w = Math.Min(d.Measure(text, font, true) + .5, Math.Max(b.Width, b.Height));
        double h = Math.Min(font + .5, breadth);
        if (vertical) (w, h) = (h, w);
        var area = new Rect(b.Left + Math.Clamp(anchor.X - b.Left - w / 2, 0, b.Width - w),
            b.Top + Math.Clamp(anchor.Y - b.Top - h / 2, 0, b.Height - h), w, h);
        var label = new ReportLabel(text, area.Left - b.Left + w / 2, area.Top - b.Top + h / 2,
            vertical ? h : w, vertical ? w : h, font, vertical ? -90 : 0);
        DrawLabel(d, part, label, sheetIndex);
    }

    private static Point NearestEdge(Part part, Point target)
    {
        var b = part.Bounds;
        if (part.Cut == null) return new Point(Math.Clamp(target.X, b.Left, b.Right), Math.Clamp(target.Y, b.Top, b.Bottom));
        Point best = default;
        double distance = double.PositiveInfinity;
        foreach (var (xs, ys) in part.Cut.Material.Loops)
        {
            var start = part.Map(xs[^1], ys[^1]);
            for (int i = 0; i < xs.Length; i++)
            {
                var end = part.Map(xs[i], ys[i]);
                var edge = end - start;
                double t = edge.LengthSquared == 0 ? 0 : Math.Clamp(((target - start) * edge) / edge.LengthSquared, 0, 1);
                var p = start + t * edge;
                double d2 = (target - p).LengthSquared;
                if (d2 < distance) (best, distance) = (p, d2);
                start = end;
            }
        }
        return best;
    }

    // One cell per printed point. Check candidate tags without scanning every placement for every small part.
    private sealed class LabelSpace
    {
        private readonly bool[,] _occupied;
        public LabelSpace(XRect plate, List<Part> parts)
        {
            _occupied = new bool[(int)Math.Ceiling(plate.Right) + 1, (int)Math.Ceiling(plate.Bottom) + 1];
            foreach (var part in parts) Reserve(part.Bounds);
        }

        public void Reserve(Rect area)
        {
            for (int x = Math.Max(0, (int)area.Left); x <= Math.Min(_occupied.GetLength(0) - 1, (int)area.Right); x++)
                for (int y = Math.Max(0, (int)area.Top); y <= Math.Min(_occupied.GetLength(1) - 1, (int)area.Bottom); y++)
                    _occupied[x, y] = true;
        }

        public bool IsFree(Rect tag)
        {
            for (int x = (int)tag.Left; x <= (int)tag.Right; x++)
                for (int y = (int)tag.Top; y <= (int)tag.Bottom; y++)
                    if (_occupied[x, y]) return false;
            return true;
        }
    }

    // A small tag in free stock keeps a thin cut visible. Never cover a neighbouring part or header.
    private static bool Leader(ReportDrawing d, Part part, string text, XRect plate,
        LabelSpace space, int sheetIndex)
    {
        var b = part.Bounds;
        var stock = new Rect(plate.Left + 1, plate.Top + 1, Math.Max(0, plate.Width - 2), Math.Max(0, plate.Height - 2));
        double w = d.Measure(text, 8, true) + 7, h = 11;
        if (stock.Width < w || stock.Height < h) return false;
        double cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2;
        foreach (var (x, y) in new (double, double)[]
        {
            (b.Right + 5, cy - h / 2), (b.Left - 5 - w, cy - h / 2),
            (cx - w / 2, b.Top - 5 - h), (cx - w / 2, b.Bottom + 5),
            (b.Left, b.Top - 5 - h), (b.Right - w, b.Top - 5 - h),
            (b.Left, b.Bottom + 5), (b.Right - w, b.Bottom + 5),
            (cx - w / 2, b.Top - 20 - h), (cx - w / 2, b.Bottom + 20),
            (b.Right + 20, cy - h / 2), (b.Left - 20 - w, cy - h / 2)
        })
        {
            var tag = new Rect(Math.Clamp(x, stock.Left, stock.Right - w), Math.Clamp(y, stock.Top, stock.Bottom - h), w, h);
            if (!space.IsFree(tag)) continue;
            var target = new Point(tag.Left + w / 2, tag.Top + h / 2);
            Point anchor = NearestEdge(part, target);
            d.Line(anchor.X, anchor.Y, target.X, target.Y, .65, Navy);
            d.Graphics.DrawRectangle(Navy, tag.X, tag.Y, w, h);
            d.Text(text, target.X, target.Y, 8, w - 3, true, XBrushes.White, XStringAlignment.Center);
            d.Selection?.Add(sheetIndex, part.Id, new RectangleGeometry(tag));
            space.Reserve(tag);
            return true;
        }
        return false;
    }

    private static void Dimensions(ReportDrawing d, XRect plate, SheetResult sheet)
    {
        void Dimension(double start, double end, double edge, string text, bool vertical)
        {
            double direction = vertical ? -1 : 1;
            double y = edge + direction * 11, x = (start + end) / 2;
            double gap = d.Measure(text, 9.3) / 2 + 5;
            foreach (double tip in new[] { start, end })
            {
                d.Line(tip, edge + direction * 2, tip, y + direction * 3, .55, Muted);
                d.Line(tip - 2, y + 2, tip + 2, y - 2, .8, Muted);
            }
            if (end - start > 2 * gap)
            {
                d.Line(start, y, x - gap, y, .55, Muted);
                d.Line(x + gap, y, end, y, .55, Muted);
            }
            d.Text(text, x, y - .4, 9.3, vertical ? 112 : 144, false, Ink, XStringAlignment.Center);
        }
        Dimension(plate.Left, plate.Right, plate.Bottom, Mm(sheet.Width), false);
        var saved = d.Graphics.Save();
        d.Graphics.RotateTransform(-90);
        Dimension(-plate.Bottom, -plate.Top, plate.Left, Mm(sheet.Height), true);
        d.Graphics.Restore(saved);
    }
}
