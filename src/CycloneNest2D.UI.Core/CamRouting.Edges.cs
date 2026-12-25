using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

/// <summary>Đoạn chung theo chiều gốc của FirstId. Hai khoảng cách tính từ đầu mỗi đường gốc (mm).</summary>
public sealed record CamEdge(string Id, string FirstId, string SecondId, PathPoint Start, PathPoint End)
{
    public double Length => double.Hypot(End.X - Start.X, End.Y - Start.Y);
    public double FirstOffset { get; internal init; } = double.NaN;
    public double SecondOffset { get; internal init; } = double.NaN;
}

public static partial class CamRouting
{
    // Broad phase only. This bucket width is not a machining tolerance.
    private const double BucketWidth = 0.001;

    private sealed record Segment(CamPath Path, int Index, double Offset, double Length,
        PathPoint A, PathPoint B, double Ux, double Uy, bool CounterClockwise)
    {
        public double Along(PathPoint p) => (p.X - A.X) * Ux + (p.Y - A.Y) * Uy;
        public double Across(PathPoint p) => Math.Abs((p.X - A.X) * Uy - (p.Y - A.Y) * Ux);
        public PathPoint At(double distance) => (A.X + Ux * distance, A.Y + Uy * distance);

        // Absolute distances make the index independent of line direction, even
        // when adjacent polygons have different winding or cross a sheet axis.
        public long Bucket { get; } = (long)Math.Floor(Math.Abs(A.X * Uy - A.Y * Ux) / BucketWidth);
        private double T1 { get; } = A.X * Ux + A.Y * Uy;
        private double T2 { get; } = B.X * Ux + B.Y * Uy;
        public double Min => T1 * T2 <= 0 ? 0 : Math.Min(Math.Abs(T1), Math.Abs(T2));
        public double Max => Math.Max(Math.Abs(T1), Math.Abs(T2));
    }

    /// <summary>Chỉ xét đoạn thẳng thật, hai miền vật liệu khác nhau nằm ở hai phía đường chung.</summary>
    public static IReadOnlyList<CamEdge> FindEdges(IReadOnlyList<CamPath> paths)
    {
        // Sweep along the supporting lines so long rows of aligned parts do
        // not require testing every earlier segment on the same line.
        var active = new Dictionary<long, List<Segment>>();
        var result = new List<CamEdge>();
        foreach (var current in paths.SelectMany(Segments).OrderBy(s => s.Min))
        {
            for (int delta = -1; delta <= 1; delta++)
            {
                if (!active.TryGetValue(current.Bucket + delta, out var candidates)) continue;
                candidates.RemoveAll(s => s.Max + BucketWidth < current.Min);
                foreach (var other in candidates)
                {
                    if (other.Path.PartIndex == current.Path.PartIndex) continue;
                    var edge = string.CompareOrdinal(current.Path.Id, other.Path.Id) < 0
                        ? Overlap(current, other) : Overlap(other, current);
                    if (edge != null) result.Add(edge);
                }
            }
            if (!active.TryGetValue(current.Bucket, out var bucket)) active.Add(current.Bucket, bucket = []);
            bucket.Add(current);
        }
        return result.OrderBy(e => e.Id, StringComparer.Ordinal).ToArray();
    }

    private static IEnumerable<Segment> Segments(CamPath path)
    {
        if (!path.IsClosed || path.Kind != CamPathKind.Outer) yield break;
        var points = path.Points;
        if (path.StraightSegments is { } flags && flags.Count != points.Count)
            throw new InvalidDataException("Không xác định được các đoạn thẳng của biên ngoài.");
        var origin = points[0];
        double area2 = 0;
        for (int i = 1; i < points.Count - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            area2 += (a.X - origin.X) * (b.Y - origin.Y) - (a.Y - origin.Y) * (b.X - origin.X);
        }
        if (area2 == 0 || !double.IsFinite(area2)) yield break;

        double offset = 0;
        for (int i = 0; i < points.Count; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            double dx = b.X - a.X, dy = b.Y - a.Y, length = double.Hypot(dx, dy);
            if (length > Epsilon && path.StraightSegments?[i] != false)
                yield return new Segment(path, i, offset, length, a, b, dx / length, dy / length, area2 > 0);
            offset += length;
        }
    }

    private static CamEdge? Overlap(Segment a, Segment b)
    {
        if (Math.Abs(a.Ux * b.Uy - a.Uy * b.Ux) > 1e-10 ||
            a.Across(b.A) > Epsilon || a.Across(b.B) > Epsilon ||
            b.Across(a.A) > Epsilon || b.Across(a.B) > Epsilon) return null;
        bool sameDirection = a.Ux * b.Ux + a.Uy * b.Uy > 0;
        if (sameDirection == (a.CounterClockwise == b.CounterClockwise)) return null;

        double start = Math.Max(0, a.Along(sameDirection ? b.A : b.B));
        double end = Math.Min(a.Length, a.Along(sameDirection ? b.B : b.A));
        if (end - start <= Epsilon) return null;
        var from = a.At(start);
        var to = a.At(end);
        string id = FormattableString.Invariant($"{a.Path.Id}:{a.Index}|{b.Path.Id}:{b.Index}");
        return new CamEdge(id, a.Path.Id, b.Path.Id, from, to)
        {
            FirstOffset = a.Offset + start,
            SecondOffset = b.Offset + Math.Max(0, b.Along(sameDirection ? from : to))
        };
    }
}
