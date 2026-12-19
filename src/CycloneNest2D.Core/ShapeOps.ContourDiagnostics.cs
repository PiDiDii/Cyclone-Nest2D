namespace CycloneNest2D.Core;

public static partial class ShapeOps
{
    // A stray LINE over a polyline segment creates two degree-three vertices.
    // Keep the segment with proven continuity at both ends. A shared pair of
    // snapped nodes alone is insufficient evidence for removing a cut.
    private static List<int>? RemoveCoincidentLines(LoopSet result, List<Edge> edges, List<LineSeg?> sourceLines,
        List<(int Edge, int End)>[] adj, bool[] active)
    {
        List<LineSeg>? duplicates = null;
        List<int>? retained = null;
        for (int a = 0; a < adj.Length; a++)
        {
            if (adj[a].Count != 3) continue;
            for (int k = 0; k < 3; k++)
            {
                var (i, p) = adj[a][(k + 1) % 3];
                var (j, q) = adj[a][(k + 2) % 3];
                var first = edges[i];
                var second = edges[j];
                if (sourceLines[i] is not { } left || sourceLines[j] is not { } right || ReferenceEquals(left, right) ||
                    !left.Layer.Equals(right.Layer, StringComparison.OrdinalIgnoreCase)) continue;

                int b = p == 0 ? first.N1 : first.N0;
                if (b <= a || b != (q == 0 ? second.N1 : second.N0) || adj[b].Count != 3) continue;
                var atA = adj[a][k];
                var atB = adj[b].First(link => link.Edge != i && link.Edge != j);
                if (atA.Edge == atB.Edge) continue; // three parallel links, no unique path

                var prev = edges[atA.Edge].Tip(atA.End);
                var next = edges[atB.Edge].Tip(atB.End);
                // The corner retry can trim two crossing edges in the graph. Compare
                // the unmodified LINE coordinates even when evaluating that retry.
                var a1 = Tip(left, p);
                var b1 = Tip(left, 1 - p);
                var a2 = Tip(right, q);
                var b2 = Tip(right, 1 - q);
                double da = Distance(a1, a2), db = Distance(b1, b2);
                const double coincident = 1e-6;
                double span = Math.Min(Distance(a1, b1), Distance(a2, b2));
                if (Math.Min(da, db) > coincident ||
                    Math.Max(da, db) > Math.Min(JoinTol / 4, span * 0.001)) continue;

                double gap1 = Math.Max(Distance(a1, prev), Distance(b1, next));
                double gap2 = Math.Max(Distance(a2, prev), Distance(b2, next));
                if (Math.Min(gap1, gap2) > coincident) continue;
                // Keep the first occurrence for exact copies, independently of
                // which endpoint was visited first.
                int discard = gap1 == gap2 ? Math.Max(i, j) : gap1 < gap2 ? j : i;
                (duplicates ??= []).Add(discard == j ? right : left);
                (retained ??= []).Add(discard == j ? i : j);
                active[discard] = false;
                adj[a].RemoveAll(link => link.Edge == discard);
                adj[b].RemoveAll(link => link.Edge == discard);
                break;
            }
        }
        if (duplicates != null) result.DuplicateLines = duplicates;
        return retained;

        static (double X, double Y) Tip(LineSeg line, int end) =>
            end == 0 ? (line.X1, line.Y1) : (line.X2, line.Y2);

        static double Distance((double X, double Y) a, (double X, double Y) b) =>
            double.Hypot(a.X - b.X, a.Y - b.Y);
    }

    private static void CollectIssuePoints(LoopSet result, List<(double X, double Y)> nodes,
        List<(int Edge, int End)>[] adjacency)
    {
        if (result.Reliable && result.OuterContours == 1 && result.DuplicateLines.Count == 0) return;
        var points = new List<(double X, double Y)>();
        foreach (var line in result.DuplicateLines)
            points.Add(((line.X1 + line.X2) / 2, (line.Y1 + line.Y2) / 2));
        if (!result.Reliable)
        {
            // Use the initial degrees, before pruning. A broken chain has two
            // free tips, not a fault at every intermediate vertex.
            for (int i = 0; i < adjacency.Length; i++)
                if (adjacency[i].Count is 1 or > 2) points.Add(nodes[i]);
        }
        else if (result.OuterContours > 1 && result.OuterLoopIndices is { } outer)
        {
            foreach (int i in outer)
                points.Add((result.Loops[i].X[0], result.Loops[i].Y[0]));
        }
        result.IssuePoints = points;
    }
}
