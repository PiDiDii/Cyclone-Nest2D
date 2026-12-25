using CycloneNest2D.Core;
using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

public enum CamPathKind { Mark, Hole, Outer }

/// <summary>Đường xem trước trong hệ tọa độ tấm (mm). Vòng kín không lặp điểm đầu.</summary>
public sealed record CamPath(string Id, int PartIndex, string PartLabel, CamPathKind Kind,
    IReadOnlyList<PathPoint> Points, bool IsClosed)
{
    public IReadOnlyList<PathPoint> Points { get; } = Points;
    public bool IsClosed { get; } = IsClosed;
    public double Length { get; } = Measure(Points, IsClosed);
    public IReadOnlyList<bool>? StraightSegments { get; init; }
    public CircleSeg? SourceCircle { get; init; }
    public string PartName { get; init; } = PartLabel;
    public double Angle { get; init; }

    private static double Measure(IReadOnlyList<PathPoint> points, bool closed)
    {
        if (points.Count < (closed ? 3 : 2) || (closed && points[0] == points[^1]))
            throw new InvalidDataException("Đường gia công không đủ điểm phân biệt.");
        double length = 0;
        for (int i = 0; i < points.Count - (closed ? 0 : 1); i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            length += double.Hypot(b.X - a.X, b.Y - a.Y);
        }
        if (!double.IsFinite(length) || length <= 0)
            throw new InvalidDataException("Đường gia công có tọa độ hoặc chiều dài không hợp lệ.");
        return length;
    }
}

public static class CamGeometry
{
    /// <summary>Dựng đường để hiển thị và chỉnh điểm bắt đầu. Giữ nguyên dữ liệu Nesting và DXF.</summary>
    public static IReadOnlyList<CamPath> Build(SheetResult sheet)
    {
        if (!double.IsFinite(sheet.Width) || !double.IsFinite(sheet.Height) ||
            sheet.Width <= 0 || sheet.Height <= 0)
            throw new InvalidDataException("Kích thước tấm không hợp lệ. Hãy kiểm tra khổ tấm trong Nesting.");

        var paths = new List<CamPath>();
        var holesByOutline = new Dictionary<PlacementOutline, bool[]>();
        var checkedShapes = new HashSet<DxfShape>();
        // Repeated patterns may have different instance numbers and placement
        // list order. The rank is local to a layout, PartIndex addresses the
        // original list. Angles other than legacy Rotated are baked into Shape.
        var placements = sheet.Placements.Select((part, index) => (part, index))
            .OrderBy(p => p.part.Y).ThenBy(p => p.part.X)
            .ThenBy(p => p.part.PartName.Trim(), StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.part.Width).ThenBy(p => p.part.Height).ThenBy(p => p.part.AngleDeg)
            .ThenBy(p => p.part.Rotated)
            .ThenBy(p => NestingPatternGrouping.CamShapeKeyFor(p.part.Shape), StringComparer.Ordinal);
        int rank = 0;
        foreach (var (part, index) in placements)
        {
            string label = $"{part.PartName} #{part.Instance}";
            var angle = ((part.AngleDeg + (part.Rotated ? 90 : 0)) % 360 + 360) % 360;
            try
            {
                if (!double.IsFinite(part.X) || !double.IsFinite(part.Y) ||
                    !double.IsFinite(part.Width) || !double.IsFinite(part.Height) ||
                    part.Width <= 0 || part.Height <= 0 || !double.IsFinite(part.AngleDeg))
                    throw new InvalidDataException("Vị trí hoặc kích thước không hợp lệ.");

                if (part.Shape is { } source && checkedShapes.Add(source) &&
                    !source.Segments.All(ValidSegment))
                    throw new InvalidDataException("Có nét Cut không hợp lệ. Hãy kiểm tra lại bản vẽ.");

                var outline = PlacementOutline.For(part);
                if (!holesByOutline.TryGetValue(outline, out var holes))
                    holesByOutline.Add(outline, holes = ShapeOps.CamHoleFlags(outline));

                if (part.Shape is { MarkSegments.Count: > 0 } shape)
                {
                    int markIndex = 0;
                    foreach (var mark in shape.PlaceMarks(part.X, part.Y, part.Rotated))
                    {
                        var (points, closed) = ShapeOps.SampleCamMark(mark);
                        paths.Add(new CamPath(FormattableString.Invariant($"p{rank}-M{markIndex++}"),
                            index, label, CamPathKind.Mark, Array.AsReadOnly(points), closed)
                            { PartName = part.PartName.Trim(), Angle = angle, SourceCircle = mark as CircleSeg });
                    }
                    if (markIndex != shape.MarkSegments.Count)
                        throw new InvalidDataException("Có nét khắc chưa được hỗ trợ.");
                }
                var loops = outline.Project(part.X, part.Y);
                var placed = part.Shape != null && part.Shape.Segments.Any(s => s is not LineSeg)
                    ? part.Shape.Place(part.X, part.Y, part.Rotated).ToArray() : null;
                var lines = placed?.OfType<LineSeg>().ToArray();
                var circles = placed?.OfType<CircleSeg>().ToLookup(c => (Math.Round(c.Cx + c.R, 6), Math.Round(c.Cy, 6)));
                for (int i = 0; i < loops.Count; i++)
                {
                    var kind = holes[i] ? CamPathKind.Hole : CamPathKind.Outer;
                    var id = FormattableString.Invariant($"p{rank}-{(holes[i] ? 'H' : 'O')}{i}");
                    var loop = loops[i];
                    paths.Add(new CamPath(id, index, label, kind, Array.AsReadOnly(loop), true)
                    {
                        PartName = part.PartName.Trim(), Angle = angle,
                        SourceCircle = circles?[(Math.Round(loop[0].X, 6), Math.Round(loop[0].Y, 6))]
                            .FirstOrDefault(c => loop.All(p => Math.Abs(double.Hypot(p.X - c.Cx, p.Y - c.Cy) - c.R) < 1e-7)),
                        StraightSegments = lines == null ? null : loop.Select((a, j) =>
                            lines.Any(l => IsSourceLine(a, loop[(j + 1) % loop.Length], l))).ToArray()
                    });
                }
                rank++;
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{label} · {ex.Message}", ex);
            }
        }
        return paths.OrderBy(path => path.Kind).ToArray();
    }

    // Never offer a chord of a sampled circle or arc as a shared straight edge.
    private static bool IsSourceLine(PathPoint a, PathPoint b, LineSeg line)
    {
        static bool Same(PathPoint p, double x, double y) =>
            Math.Abs(p.X - x) <= 1e-6 && Math.Abs(p.Y - y) <= 1e-6;
        return Same(a, line.X1, line.Y1) && Same(b, line.X2, line.Y2) ||
               Same(b, line.X1, line.Y1) && Same(a, line.X2, line.Y2);
    }

    // Place() dispatches only supported types and Build() assumes valid radii.
    // Catch damaged source geometry before either step could omit a Cut entity.
    private static bool ValidSegment(Seg segment) => segment switch
    {
        LineSeg l => double.IsFinite(l.X1) && double.IsFinite(l.Y1) &&
                     double.IsFinite(l.X2) && double.IsFinite(l.Y2),
        CircleSeg c => double.IsFinite(c.Cx) && double.IsFinite(c.Cy) &&
                       double.IsFinite(c.R) && c.R > 0,
        ArcSeg a => double.IsFinite(a.Cx) && double.IsFinite(a.Cy) &&
                    double.IsFinite(a.R) && a.R > 0 && double.IsFinite(a.StartRad) &&
                    Math.Abs(a.SweepRad) is > 0 and <= Math.Tau + 1e-9,
        _ => false
    };

    /// <summary>Vị trí theo tỉ lệ chiều dài. Tỉ lệ 1 của đường kín trở về điểm đầu.</summary>
    public static PathPoint PointAt(CamPath path, double fraction)
    {
        if (!double.IsFinite(fraction)) throw new ArgumentOutOfRangeException(nameof(fraction));
        var points = path.Points;
        if (fraction <= 0) return points[0];
        var end = path.IsClosed ? points[0] : points[^1];
        if (fraction >= 1) return end;
        double remaining = path.Length * fraction;
        for (int i = 0; i < points.Count - (path.IsClosed ? 0 : 1); i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            double length = double.Hypot(b.X - a.X, b.Y - a.Y);
            if (length > 0 && remaining <= length)
            {
                double t = remaining / length;
                return (a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y));
            }
            remaining -= length;
        }
        return end;
    }

    /// <summary>Chiếu chuột lên đoạn gần nhất. Trả về tỉ lệ dọc đường và khoảng cách tính bằng mm.</summary>
    public static (double Fraction, double Distance) Project(CamPath path, double x, double y)
    {
        if (!double.IsFinite(x)) throw new ArgumentOutOfRangeException(nameof(x));
        if (!double.IsFinite(y)) throw new ArgumentOutOfRangeException(nameof(y));
        var points = path.Points;
        double bestDistance2 = double.PositiveInfinity, offset = 0, nearest = 0;
        for (int i = 0; i < points.Count - (path.IsClosed ? 0 : 1); i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length2 = dx * dx + dy * dy;
            if (length2 == 0) continue;
            double t = Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / length2, 0, 1);
            double rx = x - a.X - t * dx, ry = y - a.Y - t * dy;
            double distance2 = rx * rx + ry * ry;
            double length = Math.Sqrt(length2);
            if (distance2 < bestDistance2)
            {
                bestDistance2 = distance2;
                nearest = offset + t * length;
            }
            offset += length;
        }
        return (Math.Clamp(nearest / path.Length, 0, 1), Math.Sqrt(bestDistance2));
    }
}
