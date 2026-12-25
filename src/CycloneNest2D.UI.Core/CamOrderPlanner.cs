using Point = (double X, double Y);

namespace CycloneNest2D.UI;

public enum CamOrderDirection
{
    Nesting, Nearest, Rows, LeftToRight, TopToBottom, CenterOut,
    RightToLeft, BottomToTop, Clockwise, Counterclockwise, SmallFirst
}

public enum CamInnerOrder { Nearest, MatchDirection, SmallFirst }
public sealed record CamOrderOptions(CamOrderDirection Direction, CamInnerOrder Inner);
public sealed record CamOrderProposal(CamOptimizationResult? Result, string? Error);

/// <summary>Orders parts by the chosen direction while respecting contour precedence and locked slots.</summary>
public static class CamOrderPlanner
{
    private sealed record Part(int Id, Point Center, double Bottom, double Top, double Area);
    private static double Distance(Point a, Point b) => double.Hypot(a.X - b.X, a.Y - b.Y);
    private static Point Center(CamPath path) =>
        ((path.Points.Min(p => p.X) + path.Points.Max(p => p.X)) / 2,
         (path.Points.Min(p => p.Y) + path.Points.Max(p => p.Y)) / 2);

    public static CamOrderProposal Plan(CamOptimizationRequest request, CamOrderOptions options,
        CancellationToken token = default)
    {
        if (!Enum.IsDefined(options.Direction) || !Enum.IsDefined(options.Inner))
            return new(null, "Hướng cắt không hợp lệ.");
        var paths = request.Paths;
        if (paths.Count == 0) return new(null, "Mẫu chưa có đường gia công.");
        token.ThrowIfCancellationRequested();
        var constraints = new CamOrderConstraints(paths, request.Shared, token);
        var pinned = Enumerable.Range(0, paths.Count).Where(i => request.Edits[paths[i].Id].OrderLocked).ToHashSet();
        // Give prerequisites of a locked slot priority over otherwise preferred contours.
        var degrees = constraints.Indegree.ToArray();
        var queue = new Queue<int>(Enumerable.Range(0, paths.Count).Where(i => degrees[i] == 0));
        var topology = new List<int>(paths.Count);
        while (queue.TryDequeue(out int node))
        {
            token.ThrowIfCancellationRequested();
            topology.Add(node);
            foreach (int next in constraints.Successors[node]) if (--degrees[next] == 0) queue.Enqueue(next);
        }
        if (topology.Count != paths.Count) return new(null, "Quan hệ bao có vòng lặp.");
        var due = Enumerable.Repeat(int.MaxValue, paths.Count).ToArray();
        foreach (int i in pinned) due[i] = i;
        for (int i = topology.Count - 1; i >= 0; i--)
            foreach (int next in constraints.Successors[topology[i]])
                if (due[next] != int.MaxValue) due[topology[i]] = Math.Min(due[topology[i]], due[next] - 1);
        if (due.Any(d => d < 0) || pinned.Any(i => due[i] < i))
            return new(null, "Vị trí khóa xung đột với quan hệ bao.");
        var groups = paths.GroupBy(p => p.PartIndex).Select(g =>
        {
            var points = g.SelectMany(p => p.Points).ToArray();
            double l = points.Min(p => p.X), r = points.Max(p => p.X);
            double b = points.Min(p => p.Y), t = points.Max(p => p.Y);
            double area = Math.Max(0, g.Where(p => p.Kind == CamPathKind.Outer).Sum(Area) -
                g.Where(p => p.Kind == CamPathKind.Hole).Sum(Area));
            return new Part(g.Key, ((l + r) / 2, (b + t) / 2), b, t, area);
        }).ToArray();
        Point center = (request.Width / 2, request.Height / 2);
        double Angle(Part p) => (Math.Atan2(p.Center.Y - center.Y, p.Center.X - center.X) + 2 * Math.PI) % (2 * Math.PI);
        IEnumerable<Part> spatial = options.Direction switch
        {
            CamOrderDirection.Nesting => groups.OrderBy(p => p.Id),
            CamOrderDirection.Nearest => Nearest(groups, p => p.Center, (0, 0), p => p.Id, token),
            CamOrderDirection.Rows => Rows(groups),
            CamOrderDirection.LeftToRight => groups.OrderBy(p => p.Center.X).ThenByDescending(p => p.Center.Y),
            CamOrderDirection.RightToLeft => groups.OrderByDescending(p => p.Center.X).ThenByDescending(p => p.Center.Y),
            CamOrderDirection.TopToBottom => groups.OrderByDescending(p => p.Center.Y).ThenBy(p => p.Center.X),
            CamOrderDirection.BottomToTop => groups.OrderBy(p => p.Center.Y).ThenBy(p => p.Center.X),
            CamOrderDirection.CenterOut => groups.OrderBy(p => Distance(p.Center, center)).ThenBy(p => p.Id),
            CamOrderDirection.Clockwise => groups.OrderByDescending(Angle).ThenBy(p => Distance(p.Center, center)),
            CamOrderDirection.Counterclockwise => groups.OrderBy(Angle).ThenBy(p => Distance(p.Center, center)),
            CamOrderDirection.SmallFirst => groups.OrderBy(p => p.Area).ThenBy(p => p.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        };
        var ranks = spatial.Select((p, i) => (p.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var local = new int[paths.Count];
        foreach (var group in Enumerable.Range(0, paths.Count).GroupBy(i => paths[i].PartIndex))
        {
            token.ThrowIfCancellationRequested();
            var holes = group.Where(i => paths[i].Kind == CamPathKind.Hole).ToArray();
            var outer = group.Select(i => paths[i]).FirstOrDefault(p => p.Kind == CamPathKind.Outer);
            Point start = outer == null ? Center(paths[group.First()]) :
                CamGeometry.PointAt(outer, request.Edits[outer.Id].Start);
            IEnumerable<int> ordered = options.Inner switch
            {
                CamInnerOrder.Nearest => Nearest(holes, i => Center(paths[i]), start, i => i, token),
                CamInnerOrder.SmallFirst => holes.OrderBy(i => Area(paths[i])).ThenBy(i => i),
                _ => Match(holes, paths, options.Direction, center, start, token)
            };
            int rank = 0;
            foreach (int i in ordered) local[i] = rank++;
        }
        int Compare(int a, int b)
        {
            int c = due[a].CompareTo(due[b]);
            if (c == 0) c = ranks[paths[a].PartIndex].CompareTo(ranks[paths[b].PartIndex]);
            if (c == 0) c = paths[a].Kind.CompareTo(paths[b].Kind);
            if (c == 0) c = local[a].CompareTo(local[b]);
            return c == 0 ? a.CompareTo(b) : c;
        }
        var ready = new SortedSet<int>(Comparer<int>.Create(Compare));
        var indegree = constraints.Indegree.ToArray();
        for (int i = 0; i < paths.Count; i++) if (indegree[i] == 0 && !pinned.Contains(i)) ready.Add(i);
        var order = new CamPath[paths.Count];
        for (int pos = 0; pos < paths.Count; pos++)
        {
            token.ThrowIfCancellationRequested();
            int next = pinned.Contains(pos) ? (indegree[pos] == 0 ? pos : -1) : ready.Count > 0 ? ready.Min : -1;
            if (next < 0) return new(null, "Hướng đã chọn xung đột với thứ tự khóa hoặc quan hệ bao.");
            order[pos] = paths[next];
            ready.Remove(next);
            foreach (int successor in constraints.Successors[next])
                if (--indegree[successor] == 0 && !pinned.Contains(successor)) ready.Add(successor);
        }
        var before = CamOptimizer.Measure(paths, request.Edits, request.Shared, token);
        CamRouteMetrics after;
        try { after = CamOptimizer.Measure(order, request.Edits, request.Shared, token); }
        catch (InvalidDataException ex) { return new(null, ex.Message); }
        if (after.Pierces > before.Pierces)
            return new(null, "Hướng này làm tăng lượt đục do cạnh chung. Hãy chọn hướng khác.");
        bool changed = !order.SequenceEqual(paths);
        return new(new(request.Revision, order, request.Edits, before, after, changed,
            changed ? "Đã giữ quan hệ bao và các khóa." : "Thứ tự hiện tại đã phù hợp."), null);
    }

    private static double Area(CamPath p)
    {
        double area = 0;
        for (int i = 0; i < p.Points.Count; i++)
        {
            var a = p.Points[i]; var b = p.Points[(i + 1) % p.Points.Count];
            area += a.X * b.Y - a.Y * b.X;
        }
        return Math.Abs(area) / 2;
    }

    private static IEnumerable<Part> Rows(Part[] parts)
    {
        var remaining = parts.OrderByDescending(p => p.Center.Y).ThenBy(p => p.Center.X).ToList();
        int row = 0;
        for (int i = 0; i < remaining.Count;)
        {
            int j = i + 1;
            double bottom = remaining[i].Bottom, top = remaining[i].Top;
            while (j < remaining.Count && remaining[j].Top >= bottom && remaining[j].Bottom <= top)
            {
                bottom = Math.Max(bottom, remaining[j].Bottom);
                top = Math.Min(top, remaining[j].Top);
                j++;
            }
            var band = remaining.GetRange(i, j - i);
            foreach (var p in row++ % 2 == 0 ? band.OrderBy(p => p.Center.X) : band.OrderByDescending(p => p.Center.X))
                yield return p;
            i = j;
        }
    }

    private static IEnumerable<int> Match(int[] holes, IReadOnlyList<CamPath> paths, CamOrderDirection direction,
        Point center, Point start, CancellationToken token)
    {
        var items = holes.Select(i => (Index: i, Center: Center(paths[i])));
        double Angle(Point p) => (Math.Atan2(p.Y - center.Y, p.X - center.X) + 2 * Math.PI) % (2 * Math.PI);
        return direction switch
        {
            CamOrderDirection.Nearest => Nearest(holes, i => Center(paths[i]), start, i => i, token),
            CamOrderDirection.Rows => Rows(holes.Select(i => new Part(i, Center(paths[i]),
                paths[i].Points.Min(p => p.Y), paths[i].Points.Max(p => p.Y), Area(paths[i]))).ToArray()).Select(p => p.Id),
            CamOrderDirection.LeftToRight => items.OrderBy(p => p.Center.X).Select(p => p.Index),
            CamOrderDirection.RightToLeft => items.OrderByDescending(p => p.Center.X).Select(p => p.Index),
            CamOrderDirection.TopToBottom => items.OrderByDescending(p => p.Center.Y).Select(p => p.Index),
            CamOrderDirection.BottomToTop => items.OrderBy(p => p.Center.Y).Select(p => p.Index),
            CamOrderDirection.CenterOut => items.OrderBy(p => Distance(p.Center, center)).Select(p => p.Index),
            CamOrderDirection.Clockwise => items.OrderByDescending(p => Angle(p.Center)).Select(p => p.Index),
            CamOrderDirection.Counterclockwise => items.OrderBy(p => Angle(p.Center)).Select(p => p.Index),
            CamOrderDirection.SmallFirst => holes.OrderBy(i => Area(paths[i])),
            _ => holes.OrderBy(i => i)
        };
    }

    private static IEnumerable<T> Nearest<T>(IEnumerable<T> items, Func<T, Point> point, Point head,
        Func<T, int> id, CancellationToken token)
    {
        var lookup = items.ToDictionary(id);
        var ready = new SortedSet<(double X, int Id)>(lookup.Select(p => (point(p.Value).X, p.Key)));
        while (ready.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            int best = -1;
            double distance = double.PositiveInfinity;
            Search(ready.GetViewBetween((head.X, int.MinValue), (double.PositiveInfinity, int.MaxValue)));
            Search(ready.GetViewBetween((double.NegativeInfinity, int.MinValue), (head.X, int.MinValue)).Reverse());
            void Search(IEnumerable<(double X, int Id)> side)
            {
                foreach (var item in side)
                {
                    if (Math.Abs(item.X - head.X) > distance) break;
                    double d = Distance(head, point(lookup[item.Id]));
                    if (d < distance || d == distance && item.Id < best) (best, distance) = (item.Id, d);
                }
            }
            var chosen = lookup[best];
            head = point(chosen);
            ready.Remove((head.X, best));
            yield return chosen;
        }
    }
}
