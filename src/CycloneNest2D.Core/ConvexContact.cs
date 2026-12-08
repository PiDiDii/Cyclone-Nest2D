using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CycloneNest2D.Tests")]

namespace CycloneNest2D.Core;

internal static class ConvexContact
{
    // A normal of either polygon defines a supporting line of A + (-B).
    // Intersect its clearance-offset line with the usable sheet's four edges.
    internal static IEnumerable<(double X, double Y)> OnSheetEdges(LoopSet fixedShape, double fx, double fy,
        LoopSet moving, Rect bounds, double gap)
    {
        foreach (var (x, y, offset) in Supports(fixedShape, fx, fy, moving, gap))
        {
            if (Math.Abs(x) < 1e-9 || Math.Abs(y) < 1e-9) continue;
            yield return (bounds.X, (offset - x * bounds.X) / y);
            yield return (bounds.Right, (offset - x * bounds.Right) / y);
            yield return ((offset - y * bounds.Y) / x, bounds.Y);
            yield return ((offset - y * bounds.Top) / x, bounds.Top);
        }
    }

    internal readonly record struct Support(double X, double Y, double Offset)
    {
        internal bool Intersects(Support other, out double x, out double y)
        {
            x = y = 0;
            double det = X * other.Y - Y * other.X;
            if (Math.Abs(det) < 1e-9) return false;
            x = (Offset * other.Y - Y * other.Offset) / det;
            y = (X * other.Offset - Offset * other.X) / det;
            return true;
        }
    }

    internal static IEnumerable<Support> Supports(LoopSet fixedShape, double fx, double fy, LoopSet moving, double gap)
    {
        if (!Eligible(fixedShape) || !Eligible(moving)) yield break;
        var a = fixedShape.Loops[0];
        var b = moving.Loops[0];
        foreach (var loop in new[] { a, b })
        for (int i = 0; i < loop.X.Length; i++)
        {
            int j = (i + 1) % loop.X.Length;
            double nx = loop.Y[j] - loop.Y[i], ny = loop.X[i] - loop.X[j];
            double length = Math.Sqrt(nx * nx + ny * ny);
            if (length < 1e-9) continue;
            nx /= length;
            ny /= length;
            foreach (int sign in new[] { 1, -1 })
            {
                double x = sign * nx, y = sign * ny;
                double supportA = double.NegativeInfinity, supportB = double.PositiveInfinity;
                for (int k = 0; k < a.X.Length; k++)
                    supportA = Math.Max(supportA, x * a.X[k] + y * a.Y[k]);
                for (int k = 0; k < b.X.Length; k++)
                    supportB = Math.Min(supportB, x * b.X[k] + y * b.Y[k]);
                double offset = x * fx + y * fy + supportA - supportB + gap;
                yield return new Support(x, y, offset);
            }
        }
    }

    // Probe both sides of actual contour edges. Final containment and clearance
    // checks decide which side is usable for a recess, a hole or an island.
    internal static IEnumerable<(double X, double Y)> AlongContour(LoopSet obstacle, LoopSet moving, double gap)
    {
        if (Eligible(obstacle) || !obstacle.Reliable || !moving.Reliable) yield break;
        var vertices = moving.Loops.MaxBy(loop => loop.X.Max() - loop.X.Min());
        // Visit inner contours first on perforated parts.
        foreach (var edges in obstacle.LoopSegments.OrderBy(e => e.Length))
        {
            int stride = Math.Max(1, (edges.Length + 31) / 32);
            for (int i = 0; i < edges.Length; i += stride)
            {
                var e = edges[i];
                if (e.Len2 < 1e-18) continue;
                double length = Math.Sqrt(e.Len2);
                foreach (int sign in new[] { 1, -1 })
                {
                    double nx = -sign * e.Vy / length, ny = sign * e.Vx / length;
                    double min = double.PositiveInfinity;
                    int at = 0;
                    for (int j = 0; j < vertices.X.Length; j++)
                    {
                        double projection = nx * vertices.X[j] + ny * vertices.Y[j];
                        if (projection < min) { min = projection; at = j; }
                    }
                    foreach (double t in new[] { 0.5, 0, 1 })
                        yield return (e.X1 + t * e.Vx + gap * nx - vertices.X[at],
                            e.Y1 + t * e.Vy + gap * ny - vertices.Y[at]);
                }
            }
        }
    }

    private static bool Eligible(LoopSet shape)
    {
        if (!shape.Reliable || shape.Loops.Count != 1) return false;
        var (x, y) = shape.Loops[0];
        if (x.Length is < 3 or > 24) return false;
        int winding = 0;
        for (int i = 0; i < x.Length; i++)
        {
            int j = (i + 1) % x.Length, k = (j + 1) % x.Length;
            double cross = (x[j] - x[i]) * (y[k] - y[j]) - (y[j] - y[i]) * (x[k] - x[j]);
            if (Math.Abs(cross) <= 1e-9) continue;
            int turn = Math.Sign(cross);
            if (winding != 0 && turn != winding) return false;
            winding = turn;
        }
        return winding != 0;
    }
}
