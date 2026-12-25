namespace CycloneNest2D.Core;

public static partial class ShapeOps
{
    /// <summary>Phân loại lỗ theo đúng thứ tự vòng của PlacementOutline.Project.</summary>
    public static bool[] CamHoleFlags(PlacementOutline outline)
    {
        var material = outline.Material;
        if (!material.Reliable || !double.IsFinite(material.Area) || material.Area <= 0)
            throw new InvalidDataException(material.Problem ?? "Biên cắt không có diện tích hợp lệ.");
        // Nesting can ignore isolated strokes when calculating area. The path
        // editor must never lose them silently or turn a stroke into a loop.
        if (material.OpenChains != 0)
            throw new InvalidDataException($"Có {material.OpenChains} đường Cut hở. Kiểm tra bản vẽ hoặc chuyển nét khắc sang Attach.");

        var holes = new bool[material.Loops.Count];
        for (int i = 0; i < holes.Length; i++)
        {
            var (xs, ys) = material.Loops[i];
            if (!(PolyArea(xs, ys) > 0))
                throw new InvalidDataException("Biên cắt bị suy biến.");
            // Use the same point and even-odd rule as TraceLoops. An island
            // inside a hole is solid irrespective of the loop winding.
            for (int j = 0; j < holes.Length; j++)
            {
                if (i == j || xs[0] < material.LMinX[j] || xs[0] > material.LMaxX[j] ||
                    ys[0] < material.LMinY[j] || ys[0] > material.LMaxY[j]) continue;
                var other = material.Loops[j];
                if (PointInPoly(xs[0], ys[0], other.X, other.Y)) holes[i] = !holes[i];
            }
        }
        return holes;
    }

    /// <summary>Xấp xỉ nét Mark để xem và chọn trên bản vẽ với cùng dung sai dây cung như Cut.</summary>
    public static ((double X, double Y)[] Points, bool IsClosed) SampleCamMark(Seg mark)
    {
        if (mark is LineSeg line)
            return ([(line.X1, line.Y1), (line.X2, line.Y2)], false);
        var (cx, cy, radius, start, sweep) = mark switch
        {
            CircleSeg circle => (circle.Cx, circle.Cy, circle.R, 0.0, Math.Tau),
            ArcSeg arc => (arc.Cx, arc.Cy, arc.R, arc.StartRad, arc.SweepRad),
            _ => throw new InvalidDataException("Không hỗ trợ kiểu nét khắc này.")
        };
        if (radius <= 0 || !double.IsFinite(radius) || !double.IsFinite(sweep) ||
            sweep == 0 || Math.Abs(sweep) > Math.Tau + 1e-9 || !double.IsFinite(start))
            throw new InvalidDataException("Cung khắc có bán kính hoặc góc quét không hợp lệ.");
        bool closed = Math.Abs(sweep) >= Math.Tau - 1e-9;
        if (closed) sweep = Math.CopySign(Math.Tau, sweep);
        int steps = ArcSteps(radius, Math.Abs(sweep));
        if (closed) steps = Math.Max(8, steps);
        var points = new (double X, double Y)[closed ? steps : steps + 1];
        for (int i = 0; i < points.Length; i++)
        {
            double angle = start + i * sweep / steps;
            points[i] = (cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
        }
        return (points, closed);
    }
}
