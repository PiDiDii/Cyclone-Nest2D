using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

/// <summary>Precedence between marks, enclosed contours and the contours that release them.</summary>
internal sealed class CamOrderConstraints
{
    private const double Eps = 1e-7;
    public int[][] Successors { get; }
    public int[] Indegree { get; }

    private readonly record struct Box(double Left, double Bottom, double Right, double Top)
    {
        public bool Covers(Box b) => Left <= b.Left + Eps && Bottom <= b.Bottom + Eps &&
                                     Right >= b.Right - Eps && Top >= b.Top - Eps;
        public static Box Of(CamPath p) => new(p.Points.Min(v => v.X), p.Points.Min(v => v.Y),
            p.Points.Max(v => v.X), p.Points.Max(v => v.Y));
        public Box Union(Box b) => new(Math.Min(Left, b.Left), Math.Min(Bottom, b.Bottom),
            Math.Max(Right, b.Right), Math.Max(Top, b.Top));
        public double CenterX => (Left + Right) / 2;
        public double CenterY => (Bottom + Top) / 2;
    }

    // Bounding-volume tree keeps containment checks local on large sheets.
    private sealed class Containers
    {
        private readonly Box _bounds;
        private readonly Containers? _left, _right;
        private readonly int[]? _items;
        private readonly Box[] _boxes;

        public Containers(int[] ids, int start, int count, Box[] boxes, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            _boxes = boxes;
            _bounds = boxes[ids[start]];
            for (int i = start + 1; i < start + count; i++) _bounds = _bounds.Union(boxes[ids[i]]);
            if (count <= 12) { _items = ids[start..(start + count)]; return; }
            bool x = _bounds.Right - _bounds.Left >= _bounds.Top - _bounds.Bottom;
            Array.Sort(ids, start, count, Comparer<int>.Create((a, b) =>
                (x ? boxes[a].CenterX : boxes[a].CenterY).CompareTo(x ? boxes[b].CenterX : boxes[b].CenterY)));
            int half = count / 2;
            _left = new(ids, start, half, boxes, token);
            _right = new(ids, start + half, count - half, boxes, token);
        }

        public IEnumerable<int> Covering(Box query)
        {
            if (!_bounds.Covers(query)) yield break;
            if (_items != null)
            {
                foreach (int i in _items) if (_boxes[i].Covers(query)) yield return i;
                yield break;
            }
            foreach (int i in _left!.Covering(query)) yield return i;
            foreach (int i in _right!.Covering(query)) yield return i;
        }
    }

    public CamOrderConstraints(IReadOnlyList<CamPath> paths, IReadOnlyList<CamEdge> shared, CancellationToken token)
    {
        var index = paths.Select((p, i) => (p.Id, i)).ToDictionary(p => p.Id, p => p.i);
        var next = Enumerable.Range(0, paths.Count).Select(_ => new HashSet<int>()).ToArray();
        var boxes = paths.Select(Box.Of).ToArray();
        var cuts = Enumerable.Range(0, paths.Count)
            .Where(i => paths[i].IsClosed && paths[i].Kind != CamPathKind.Mark).ToArray();
        var cutsByPart = cuts.ToLookup(i => paths[i].PartIndex);
        var containers = cuts.Length == 0 ? null : new Containers(cuts.ToArray(), 0, cuts.Length, boxes, token);
        for (int i = 0; i < paths.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (paths[i].Kind == CamPathKind.Mark)
                foreach (int cut in cutsByPart[paths[i].PartIndex]) next[i].Add(cut);
            foreach (int outer in containers?.Covering(boxes[i]) ?? [])
            {
                if (i == outer) continue;
                if (Encloses(paths[outer], paths[i])) next[i].Add(outer);
            }
        }
        // A shared edge can release either adjacent part. Finish the prerequisites
        // of every connected outer contour before cutting any of those contours.
        var parent = Enumerable.Range(0, paths.Count).ToArray();
        int Find(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        foreach (var edge in shared)
        {
            if (!index.TryGetValue(edge.FirstId, out int a) || !index.TryGetValue(edge.SecondId, out int b))
                throw new InvalidDataException("Cạnh chung không khớp đường gia công.");
            parent[Find(a)] = Find(b);
        }
        var components = Enumerable.Range(0, paths.Count).GroupBy(Find)
            .Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.ToArray());
        if (components.Count > 0)
        {
            var extra = next.Select(set => set.ToArray()).ToArray();
            for (int i = 0; i < paths.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                foreach (int target in extra[i])
                    if (Find(i) != Find(target) && components.TryGetValue(Find(target), out var group))
                        foreach (int member in group) next[i].Add(member);
            }
        }
        Successors = next.Select(s => s.ToArray()).ToArray();
        Indegree = new int[paths.Count];
        foreach (var successors in Successors)
            foreach (int i in successors) Indegree[i]++;
    }

    // Boundary contact is allowed for shared edges. Require some strictly interior
    // geometry so coincident contours never create a precedence cycle.
    private static bool Encloses(CamPath outer, CamPath inner)
    {
        bool interior = false;
        var points = inner.Points;
        for (int i = 0; i < points.Count; i++)
        {
            if (!Test(points[i])) return false;
            if (i + 1 < points.Count || inner.IsClosed)
            {
                var b = points[(i + 1) % points.Count];
                if (!Test(((points[i].X + b.X) / 2, (points[i].Y + b.Y) / 2))) return false;
            }
        }
        return interior;

        bool Test(PathPoint p)
        {
            int location = Locate(outer.Points, p);
            interior |= location > 0;
            return location >= 0;
        }
    }

    private static int Locate(IReadOnlyList<PathPoint> polygon, PathPoint p)
    {
        bool inside = false;
        var a = polygon[^1];
        foreach (var b in polygon)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, length = double.Hypot(dx, dy);
            if (length > 0 && Math.Abs(dx * (p.Y - a.Y) - dy * (p.X - a.X)) <= Eps * length &&
                p.X >= Math.Min(a.X, b.X) - Eps && p.X <= Math.Max(a.X, b.X) + Eps &&
                p.Y >= Math.Min(a.Y, b.Y) - Eps && p.Y <= Math.Max(a.Y, b.Y) + Eps) return 0;
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * dx / dy) inside = !inside;
            a = b;
        }
        return inside ? 1 : -1;
    }

    public bool Allows(IReadOnlyList<int> order)
    {
        if (order.Count != Indegree.Length) return false;
        var positions = new int[order.Count];
        Array.Fill(positions, -1);
        for (int i = 0; i < order.Count; i++)
        {
            int n = order[i];
            if (n < 0 || n >= positions.Length || positions[n] != -1) return false;
            positions[n] = i;
        }
        for (int i = 0; i < order.Count; i++)
            foreach (int next in Successors[i])
                if (positions[i] >= positions[next]) return false;
        return true;
    }
}
