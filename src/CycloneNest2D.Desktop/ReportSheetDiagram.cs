using System.Windows;
using System.Windows.Media;
using CycloneNest2D.Core;
using PdfSharp.Drawing;
using static CycloneNest2D.Desktop.ReportDrawing;
using Rect = System.Windows.Rect;

namespace CycloneNest2D.Desktop;

internal static class ReportSheetDiagram
{
    private sealed record Part(int Id, string Name, PathGeometry Shape, Rect Bounds);

    public static XRect Draw(ReportDrawing d, NestingReportDocument report, NestingSheetSummary model,
        int sheetIndex, XRect box, PartLabelMode mode, bool compact)
    {
        var sheet = model.Sheet;
        double scale = Math.Min(box.Width / sheet.Width, box.Height / sheet.Height);
        double width = sheet.Width * scale, height = sheet.Height * scale;
        var plate = new XRect(box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height);
        d.Hatch(plate, compact ? 5.5 : 6.8);
        XPoint Map(double x, double y) => new(plate.Left + x * scale, plate.Bottom - y * scale);
        var pen = new XPen(Navy.Color, compact ? .55 : .63) { LineJoin = XLineJoin.Round };
        var parts = new List<Part>();
        foreach (var placement in sheet.Placements)
        {
            int id = report.PartIds[placement.PartName];
            var path = CutPath(placement, Map, scale);
            d.Graphics.DrawPath(pen, Tint(id), path);
            var shape = path.Internals.WpfPath;
            d.Selection?.Add(sheetIndex, id, shape);
            if (mode != PartLabelMode.None)
                parts.Add(new Part(id, placement.PartName, shape, shape.Bounds));
        }

        LabelSpace? freeSpace = null;
        foreach (var part in parts)
        {
            if (!PlaceLabel(d, part, mode, compact))
                Leader(d, part, mode, plate, freeSpace ??= new LabelSpace(plate, parts), sheetIndex);
        }
        d.Graphics.DrawRectangle(new XPen(Navy.Color, .86), plate);
        if (!compact) Dimensions(d, plate, sheet);
        return plate;
    }

    private static XGraphicsPath CutPath(Placement p, Func<double, double, XPoint> map, double scale)
    {
        var path = new XGraphicsPath { FillMode = XFillMode.Alternate };
        if (p.Shape == null)
        {
            var start = map(p.X, p.Y + p.Height);
            path.AddRectangle(start.X, start.Y, p.Width * scale, p.Height * scale);
            return path;
        }

        var loops = ShapeOps.Build(p.Shape.Place(p.X, p.Y, p.Rotated), p.Width, p.Height);
        if (!loops.Reliable || loops.Area <= 0)
            throw new InvalidOperationException($"Không thể vẽ biên cắt kín của chi tiết {p.PartName}.");
        foreach (var (xs, ys) in loops.Loops)
        {
            var points = new XPoint[xs.Length];
            for (int k = 0; k < points.Length; k++) points[k] = map(xs[k], ys[k]);
            path.AddPolygon(points);
        }
        return path;
    }

    // Check the entire text footprint, including holes and concave edges, in page coordinates.
    private static Rect? FindSpace(Part part, double w, double h)
    {
        var b = part.Bounds;
        if (w + 1 > b.Width || h + 1 > b.Height) return null;
        double dx = (b.Width - w - 1) / 2, dy = (b.Height - h - 1) / 2;
        foreach (var (ux, uy) in Candidates)
        {
            var rect = new Rect(b.X + .5 + dx * (1 + ux), b.Y + .5 + dy * (1 + uy), w, h);
            if (part.Shape.FillContains(new RectangleGeometry(rect))) return rect;
        }
        return null;
    }

    private static readonly (double, double)[] Candidates =
    [
        (0, 0), (0, -.22), (0, .22), (0, -.5), (0, .5), (-.5, 0), (.5, 0),
        (0, -.94), (0, .94), (-.94, 0), (.94, 0), (-.65, -.65), (.65, -.65),
        (-.65, .65), (.65, .65), (0, -1), (0, 1), (-1, 0), (1, 0)
    ];

    private static bool PlaceLabel(ReportDrawing d, Part part, PartLabelMode mode, bool compact)
    {
        bool withId = mode != PartLabelMode.PartName;
        string id = part.Id.ToString("D2");
        double size = compact ? 9 : 11;
        double badge = withId ? Math.Max(compact ? 19 : 23, d.Measure(id, size, true) + 5) : 0;
        double name = d.Measure(part.Name, size, true);
        double gap = withId ? 5 : 0;
        double height = compact ? 14 : 17;
        bool showName = !withId || (mode == PartLabelMode.IdAndName && part.Bounds.Height > 32 && part.Bounds.Width > 65);
        if (showName && FindSpace(part, badge + gap + name + 3, height + 2) is { } row)
        {
            if (withId)
                d.Badge(new(row.Left + 1, row.Top + 1, badge, height), part.Id, size, Navy);
            d.Text(part.Name, row.Left + 1 + badge + gap, row.Top + row.Height / 2, size, name, true, Navy);
            return true;
        }
        if (showName && withId && FindSpace(part, Math.Max(name, badge) + 6, 2 * height + 2) is { } stack)
        {
            double x = stack.Left + stack.Width / 2;
            d.Badge(new(x - badge / 2, stack.Top + 1, badge, height), part.Id, size, Navy);
            d.Text(part.Name, x, stack.Bottom - height / 2, size, name, true, Navy, XStringAlignment.Center);
            return true;
        }
        string text = withId ? id : part.Name;
        for (double font = size + (withId ? 1 : 0); font >= 7; font--)
        {
            double w = d.Measure(text, font, true);
            if (FindSpace(part, w + 1, font + 2) is not { } space) continue;
            d.Text(text, space.Left + space.Width / 2, space.Top + space.Height / 2,
                font, w, true, Navy, XStringAlignment.Center);
            return true;
        }
        return false;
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
    private static void Leader(ReportDrawing d, Part part, PartLabelMode mode, XRect plate,
        LabelSpace space, int sheetIndex)
    {
        var b = part.Bounds;
        var stock = new Rect(plate.Left + 1, plate.Top + 1, Math.Max(0, plate.Width - 2), Math.Max(0, plate.Height - 2));
        string text = mode == PartLabelMode.PartName ? part.Name : part.Id.ToString("D2");
        double w = d.Measure(text, 8, true) + 7, h = 11;
        if (stock.Width < w || stock.Height < h) return;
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
            Point anchor = part.Shape.Figures.SelectMany(f => f.GetFlattenedPathFigure().Segments
                    .OfType<PolyLineSegment>().SelectMany(s => s.Points).Prepend(f.StartPoint))
                .MinBy(p => (target - p).LengthSquared);
            d.Line(anchor.X, anchor.Y, target.X, target.Y, .65, Navy);
            d.Graphics.DrawRectangle(Navy, tag.X, tag.Y, w, h);
            d.Text(text, target.X, target.Y, 8, w - 3, true, XBrushes.White, XStringAlignment.Center);
            d.Selection?.Add(sheetIndex, part.Id, new RectangleGeometry(tag));
            space.Reserve(tag);
            return;
        }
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
