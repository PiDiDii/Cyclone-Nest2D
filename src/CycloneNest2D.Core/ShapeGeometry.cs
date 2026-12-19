namespace CycloneNest2D.Core;

/// <summary>Đoạn thẳng thuộc loop đa giác với hộp bao và vector được tính sẵn để tăng tốc kiểm tra va chạm.</summary>
public readonly record struct LoopSegment(
    double X1, double Y1, double X2, double Y2,
    double MinX, double MaxX, double MinY, double MaxY,
    double Vx, double Vy, double Len2);

/// <summary>
/// Các đường biên kín của một chi tiết (đã rời rạc hóa thành đa giác), kèm diện tích vật liệu thật.
/// Loop ngoài + loop lỗ được phân biệt bằng quy tắc even-odd (độ sâu lồng nhau).
/// </summary>
public sealed class LoopSet
{
    internal const int BlockSize = 16;
    internal readonly record struct SegmentBounds(double MinX, double MinY, double MaxX, double MaxY);
    internal SegmentBounds[][] SegmentBlocks = [];
    private int[][] _loopsByHeight = [];
    private double _bottom, _top;
    public readonly List<(double[] X, double[] Y)> Loops = new();

    /// <summary>true nếu các loop kín và biên ngoài khớp kích thước dự kiến; false thì contour không đủ tin cậy để nesting.</summary>
    public bool Reliable { get; internal set; }

    /// <summary>Số chuỗi đường hở (không tạo thành loop kín) bị bỏ qua.</summary>
    public int OpenChains { get; internal set; }
    public int OuterContours { get; internal set; }

    public string? Problem { get; internal set; }

    /// <summary>Vị trí cần kiểm tra theo hệ tọa độ các đoạn đầu vào (mm).</summary>
    public IReadOnlyList<(double X, double Y)> IssuePoints { get; internal set; } = [];

    /// <summary>Tham chiếu đến nét trùng đã bỏ khi dựng đồ thị. Không thay đổi dữ liệu nguồn.</summary>
    public IReadOnlyList<LineSeg> DuplicateLines { get; internal set; } = [];

    /// <summary>Diện tích vật liệu từ các loop; giá trị chẩn đoán của contour lỗi không được dùng để nesting.</summary>
    public double Area { get; internal set; }

    internal double[] LMinX = Array.Empty<double>(), LMinY = Array.Empty<double>(),
                      LMaxX = Array.Empty<double>(), LMaxY = Array.Empty<double>();
    internal LoopSegment[][] LoopSegments = Array.Empty<LoopSegment[]>();
    internal (double X, double Y)[] MaterialSamples = Array.Empty<(double X, double Y)>();
    internal List<int>? OuterLoopIndices;

    /// <summary>Tạo contour chữ nhật thực sự cho part chữ nhật đơn giản.</summary>
    public static LoopSet FromRect(double w, double h, string? problem = null)
    {
        var ls = new LoopSet { Reliable = true, Area = w * h, Problem = problem };
        ls.Loops.Add((new[] { 0.0, w, w, 0.0 }, new[] { 0.0, 0.0, h, h }));
        ls.Finish();
        return ls;
    }

    internal LoopSet WithFilledHoles()
    {
        if (OuterLoopIndices is not { Count: > 0 } roots || roots.Count == Loops.Count) return this;
        var filled = new LoopSet { Reliable = Reliable, Area = Area, OuterContours = OuterContours };
        foreach (int root in roots) filled.Loops.Add(Loops[root]);
        filled.Finish();
        return filled;
    }

    internal void Finish()
    {
        int n = Loops.Count;
        LMinX = new double[n]; LMinY = new double[n]; LMaxX = new double[n]; LMaxY = new double[n];
        LoopSegments = new LoopSegment[n][];
        SegmentBlocks = new SegmentBounds[n][];
        for (int i = 0; i < n; i++)
        {
            var (xs, ys) = Loops[i];
            int count = xs.Length;
            double a = double.MaxValue, b = double.MaxValue, c = double.MinValue, d = double.MinValue;
            var segs = new LoopSegment[count];
            for (int k = 0, prev = count - 1; k < count; prev = k++)
            {
                double x1 = xs[prev], y1 = ys[prev];
                double x2 = xs[k], y2 = ys[k];
                if (x2 < a) a = x2;
                if (x2 > c) c = x2;
                if (y2 < b) b = y2;
                if (y2 > d) d = y2;

                double vx = x2 - x1, vy = y2 - y1;
                double len2 = vx * vx + vy * vy;
                segs[k] = new LoopSegment(
                    x1, y1, x2, y2,
                    Math.Min(x1, x2), Math.Max(x1, x2),
                    Math.Min(y1, y2), Math.Max(y1, y2),
                    vx, vy, len2);
            }
            LMinX[i] = a; LMinY[i] = b; LMaxX[i] = c; LMaxY[i] = d;
            LoopSegments[i] = segs;
            SegmentBlocks[i] = BuildSegmentBlocks(segs);
        }

        _loopsByHeight = [];
        if (n >= 32)
        {
            _bottom = LMinY.Min();
            _top = LMaxY.Max();
            if (_top > _bottom)
            {
                var bands = Enumerable.Range(0, 32).Select(_ => new List<int>()).ToArray();
                for (int i = 0; i < n; i++)
                    for (int band = HeightBand(LMinY[i]); band <= HeightBand(LMaxY[i]); band++)
                        bands[band].Add(i);
                _loopsByHeight = bands.Select(indices => indices.ToArray()).ToArray();
            }
        }
        var materialSamples = new List<(double X, double Y)>(n);
        for (int i = 0; i < n; i++)
        {
            var (xs, ys) = Loops[i];
            foreach (ref readonly var segment in LoopSegments[i].AsSpan())
            {
                if (segment.Len2 <= 1e-24) continue;
                double length = Math.Sqrt(segment.Len2);
                double epsilon = Math.Max(1e-9, Math.Min(1e-4, length * 1e-6));
                double mx = (segment.X1 + segment.X2) / 2;
                double my = (segment.Y1 + segment.Y2) / 2;
                double nx = -segment.Vy / length * epsilon;
                double ny = segment.Vx / length * epsilon;
                if (TryAddSample(mx + nx, my + ny, xs, ys, materialSamples) ||
                    TryAddSample(mx - nx, my - ny, xs, ys, materialSamples))
                    break;
            }
        }
        MaterialSamples = materialSamples.ToArray();
    }

    private bool TryAddSample(double x, double y, double[] xs, double[] ys, List<(double X, double Y)> samples)
    {
        if (!PointInLoop(x, y, xs, ys) || !ContainsMaterial(x, y)) return false;
        samples.Add((x, y));
        return true;
    }

    private static SegmentBounds[] BuildSegmentBlocks(LoopSegment[] segments)
    {
        if (segments.Length < 2 * BlockSize) return [];
        var blocks = new SegmentBounds[(segments.Length + BlockSize - 1) / BlockSize];
        for (int block = 0; block < blocks.Length; block++)
        {
            int start = block * BlockSize;
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
            foreach (ref readonly var s in segments.AsSpan(start, Math.Min(BlockSize, segments.Length - start)))
            {
                minX = Math.Min(minX, s.MinX); minY = Math.Min(minY, s.MinY);
                maxX = Math.Max(maxX, s.MaxX); maxY = Math.Max(maxY, s.MaxY);
            }
            blocks[block] = new(minX, minY, maxX, maxY);
        }
        return blocks;
    }

    internal bool ContainsInsideOutline(double x, double y) =>
        Loops.Any(loop => PointInLoop(x, y, loop.X, loop.Y));

    private static bool PointInLoop(double x, double y, double[] xs, double[] ys)
    {
        bool inside = false;
        for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
            if ((ys[i] > y) != (ys[j] > y) &&
                x < (xs[j] - xs[i]) * (y - ys[i]) / (ys[j] - ys[i]) + xs[i])
                inside = !inside;
        return inside;
    }

    private int HeightBand(double y) => Math.Clamp((int)((y - _bottom) / (_top - _bottom) * 32), 0, 31);

    /// <summary>Điểm (x, y) có nằm trong vật liệu không (even-odd), loop dịch chuyển (dx, dy).</summary>
    public bool ContainsMaterial(double x, double y, double dx = 0, double dy = 0)
    {
        bool inside = false;
        int[]? candidates = null;
        if (dy == 0 && _loopsByHeight.Length > 0)
        {
            if (y < _bottom || y > _top) return false;
            candidates = _loopsByHeight[HeightBand(y)];
        }
        int count = candidates?.Length ?? Loops.Count;
        for (int index = 0; index < count; index++)
        {
            int loopIndex = candidates == null ? index : candidates[index];
            if (LMinX.Length == Loops.Count &&
                (x < LMinX[loopIndex] + dx || x > LMaxX[loopIndex] + dx ||
                 y < LMinY[loopIndex] + dy || y > LMaxY[loopIndex] + dy))
                continue;

            var (xs, ys) = Loops[loopIndex];
            int n = xs.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double yi = ys[i] + dy, yj = ys[j] + dy;
                if ((yi > y) != (yj > y))
                {
                    double xi = xs[i] + dx, xj = xs[j] + dx;
                    if (x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
                }
            }
        }
        return inside;
    }
}

public static partial class ShapeOps
{
    private const double ChordTol = 0.05; // sai số dây cung khi rời rạc hóa cung tròn (mm)
    private const double JoinTol = 0.02;  // hai đầu mút gần hơn mức này được coi là nối nhau (mm)

    // ---------- Xoay ----------

    /// <summary>Xoay hình quanh gốc rồi dời để góc dưới-trái hộp bao về (0,0).</summary>
    public static DxfShape Rotate(DxfShape s, double deg)
    {
        double a = Mat.Norm360(deg);
        if (a < 1e-12 || a > 360 - 1e-12) return s;

        double c, sn;
        if (Math.Abs(a - 90) < 1e-12) { c = 0; sn = 1; }
        else if (Math.Abs(a - 180) < 1e-12) { c = -1; sn = 0; }
        else if (Math.Abs(a - 270) < 1e-12) { c = 0; sn = -1; }
        else { c = Math.Cos(a * Math.PI / 180); sn = Math.Sin(a * Math.PI / 180); }
        double rad = a * Math.PI / 180;

        (double X, double Y) R(double x, double y) => (c * x - sn * y, sn * x + c * y);

        List<Seg> RotateSegments(IReadOnlyList<Seg> segments)
        {
            var rotated = new List<Seg>(segments.Count);
            foreach (var seg in segments)
            {
                switch (seg)
                {
                    case LineSeg l:
                        {
                            var p = R(l.X1, l.Y1);
                            var q = R(l.X2, l.Y2);
                            rotated.Add(new LineSeg(p.X, p.Y, q.X, q.Y, l.Layer));
                            break;
                        }
                    case CircleSeg ci:
                        {
                            var p = R(ci.Cx, ci.Cy);
                            rotated.Add(new CircleSeg(p.X, p.Y, ci.R, ci.Layer));
                            break;
                        }
                    case ArcSeg ar:
                        {
                            var p = R(ar.Cx, ar.Cy);
                            rotated.Add(new ArcSeg(p.X, p.Y, ar.R, ar.StartRad + rad, ar.SweepRad, ar.Layer));
                            break;
                        }
                }
            }
            return rotated;
        }
        var rotated = RotateSegments(s.Segments);
        var tmp = new DxfShape(s.Name, rotated, s.UnitScale, s.Layers, s.Warnings, s.ApproximatedEntities, s.LayerColors);
        double ox = -tmp.MinX, oy = -tmp.MinY;
        List<Seg> MoveSegments(IEnumerable<Seg> segments) => segments.Select(seg => seg switch
            {
                LineSeg l => new LineSeg(l.X1 + ox, l.Y1 + oy, l.X2 + ox, l.Y2 + oy, l.Layer),
                CircleSeg ci => new CircleSeg(ci.Cx + ox, ci.Cy + oy, ci.R, ci.Layer),
                ArcSeg ar => new ArcSeg(ar.Cx + ox, ar.Cy + oy, ar.R, ar.StartRad, ar.SweepRad, ar.Layer),
                _ => seg
            }).ToList();
        List<DxfTextEntity> RotateTexts(IEnumerable<DxfTextEntity> source) => source.Select(text =>
        {
            var point = R(text.X, text.Y);
            double? alignmentX = null, alignmentY = null;
            if (text.AlignmentX is { } alignX && text.AlignmentY is { } alignY)
            {
                var alignment = R(alignX, alignY);
                alignmentX = alignment.X + ox;
                alignmentY = alignment.Y + oy;
            }
            return text with
            {
                X = point.X + ox,
                Y = point.Y + oy,
                Rotation = text.Rotation + a,
                AlignmentX = alignmentX,
                AlignmentY = alignmentY
            };
        }).ToList();
        return new DxfShape(s.Name, MoveSegments(rotated), s.UnitScale, s.Layers, s.Warnings, s.ApproximatedEntities,
            s.LayerColors, RotateTexts(s.Texts), MoveSegments(RotateSegments(s.MarkSegments)), RotateTexts(s.MarkTexts));
    }

    /// <summary>Phản chiếu chi tiết trái-phải quanh trục dọc đi qua tâm hộp bao.</summary>
    public static DxfShape MirrorHorizontal(DxfShape shape)
    {
        double axis = shape.MinX + shape.MaxX;
        List<Seg> MirrorSegments(IEnumerable<Seg> segments) => segments.Select(seg => seg switch
            {
                LineSeg l => new LineSeg(axis - l.X1, l.Y1, axis - l.X2, l.Y2, l.Layer),
                CircleSeg c => new CircleSeg(axis - c.Cx, c.Cy, c.R, c.Layer),
                ArcSeg a => new ArcSeg(axis - a.Cx, a.Cy, a.R, Math.PI - a.StartRad, -a.SweepRad, a.Layer),
                _ => seg
            }).ToList();
        List<DxfTextEntity> MirrorTexts(IEnumerable<DxfTextEntity> source) => source.Select(text => text with
        {
            X = axis - text.X,
            AlignmentX = text.AlignmentX is { } alignX ? axis - alignX : null
        }).ToList();
        return new DxfShape(shape.Name, MirrorSegments(shape.Segments), shape.UnitScale, shape.Layers, shape.Warnings,
            shape.ApproximatedEntities, shape.LayerColors, MirrorTexts(shape.Texts), MirrorSegments(shape.MarkSegments),
            MirrorTexts(shape.MarkTexts));
    }

    public static DxfShape RectShape(string name, double w, double h) =>
        new(name, new Seg[]
        {
            new LineSeg(0, 0, w, 0), new LineSeg(w, 0, w, h), new LineSeg(w, h, 0, h), new LineSeg(0, h, 0, 0)
        }, 1.0, new Dictionary<string, int>(), Array.Empty<string>(), 0);

    // ---------- Dựng contour kín ----------

    private sealed class Edge
    {
        public double[] Px = Array.Empty<double>(), Py = Array.Empty<double>();
        public int N0, N1;
        public (double X, double Y) Tip(int end) => end == 0 ? (Px[0], Py[0]) : (Px[^1], Py[^1]);
    }

    /// <summary>Số đoạn để rời rạc hóa cung bán kính r, góc quét sweep (rad) sao cho sai số dây cung &lt;= ChordTol.</summary>
    private static int ArcSteps(double r, double sweepAbs)
    {
        double dTheta = r <= ChordTol ? Math.PI / 2 : 2 * Math.Acos(Math.Max(-1, 1 - ChordTol / r));
        dTheta = Math.Clamp(dTheta, 0.01, Math.PI / 2);
        return Math.Max(2, (int)Math.Ceiling(sweepAbs / dTheta));
    }

    public static LoopSet Build(DxfShape shape) => Build(shape.Segments, shape.Width, shape.Height);

    /// <summary>
    /// Kiểm tra khi tách bản vẽ tổng. Chỉ ở bước này mới dò nét trùng và lưu tham chiếu
    /// tới đoạn nguồn để bên nhập kiểm tra lại bản tách bằng Build trước khi sử dụng.
    /// </summary>
    public static LoopSet InspectDrawing(DxfShape shape) =>
        BuildCore(shape.Segments, shape.Width, shape.Height, new List<LineSeg?>());

    /// <summary>
    /// Nối các đoạn thành loop kín. Kết quả không tin cậy (Reliable=false) nếu có điểm giao &gt; 2 đường,
    /// hoặc các loop ngoài không khớp hộp bao mong đợi (biên ngoài bị hở).
    /// </summary>
    public static LoopSet Build(IEnumerable<Seg> segs, double expectW, double expectH) =>
        BuildCore(segs, expectW, expectH, null);

    private static LoopSet BuildCore(IEnumerable<Seg> segs, double expectW, double expectH, List<LineSeg?>? sourceLines)
    {
        var result = new LoopSet();
        var edges = new List<Edge>();
        var nodes = new List<(double X, double Y)>();
        var grid = new Dictionary<(long, long), List<int>>();

        int NodeId(double x, double y)
        {
            long gx = (long)Math.Floor(x / JoinTol), gy = (long)Math.Floor(y / JoinTol);
            for (long ix = gx - 1; ix <= gx + 1; ix++)
                for (long iy = gy - 1; iy <= gy + 1; iy++)
                {
                    if (!grid.TryGetValue((ix, iy), out var lst)) continue;
                    foreach (int id in lst)
                        if (Math.Abs(nodes[id].X - x) <= JoinTol && Math.Abs(nodes[id].Y - y) <= JoinTol) return id;
                }
            int nid = nodes.Count;
            nodes.Add((x, y));
            if (!grid.TryGetValue((gx, gy), out var list)) grid[(gx, gy)] = list = new List<int>();
            list.Add(nid);
            return nid;
        }

        foreach (var seg in segs)
        {
            switch (seg)
            {
                case LineSeg l:
                    {
                        if (Math.Abs(l.X1 - l.X2) < JoinTol && Math.Abs(l.Y1 - l.Y2) < JoinTol) break; // đoạn suy biến
                        sourceLines?.Add(l);
                        edges.Add(new Edge
                        {
                            Px = new[] { l.X1, l.X2 },
                            Py = new[] { l.Y1, l.Y2 },
                            N0 = NodeId(l.X1, l.Y1),
                            N1 = NodeId(l.X2, l.Y2)
                        });
                        break;
                    }
                case CircleSeg c:
                    {
                        int n = Math.Max(8, ArcSteps(c.R, 2 * Math.PI));
                        var xs = new double[n]; var ys = new double[n];
                        for (int i = 0; i < n; i++)
                        {
                            double t = 2 * Math.PI * i / n;
                            xs[i] = c.Cx + c.R * Math.Cos(t);
                            ys[i] = c.Cy + c.R * Math.Sin(t);
                        }
                        result.Loops.Add((xs, ys));
                        break;
                    }
                case ArcSeg a:
                    {
                        double sweep = a.SweepRad;
                        if (Math.Abs(sweep) >= 2 * Math.PI - 1e-9)
                        {
                            int n = Math.Max(8, ArcSteps(a.R, 2 * Math.PI));
                            var xs = new double[n]; var ys = new double[n];
                            for (int i = 0; i < n; i++)
                            {
                                double t = a.StartRad + 2 * Math.PI * i / n * Math.Sign(sweep);
                                xs[i] = a.Cx + a.R * Math.Cos(t);
                                ys[i] = a.Cy + a.R * Math.Sin(t);
                            }
                            result.Loops.Add((xs, ys));
                            break;
                        }
                        int steps = ArcSteps(a.R, Math.Abs(sweep));
                        var px = new double[steps + 1]; var py = new double[steps + 1];
                        for (int i = 0; i <= steps; i++)
                        {
                            double t = a.StartRad + sweep * i / steps;
                            px[i] = a.Cx + a.R * Math.Cos(t);
                            py[i] = a.Cy + a.R * Math.Sin(t);
                        }
                        int n0 = NodeId(px[0], py[0]), n1 = NodeId(px[steps], py[steps]);
                        sourceLines?.Add(null); // Cùng chỉ số với edges, chỉ xét cạnh thẳng cho nét trùng.
                        edges.Add(new Edge { Px = px, Py = py, N0 = n0, N1 = n1 });
                        break;
                    }
            }
        }

        int circles = result.Loops.Count;
        TraceLoops(result, edges, nodes.Count, expectW, expectH, sourceLines, out var adjacency);
        if (sourceLines != null) CollectIssuePoints(result, nodes, adjacency);
        if (result.Reliable || result.OpenChains == 0 || !JoinCrossingCorners(edges, adjacency, nodes, grid))
            return result;

        var retry = new LoopSet();
        retry.Loops.AddRange(result.Loops.Take(circles));
        TraceLoops(retry, edges, nodes.Count, expectW, expectH, sourceLines, out var retryAdjacency);
        if (retry is not { Reliable: true, OuterContours: 1, Problem: null }) return result;
        if (sourceLines != null) CollectIssuePoints(retry, nodes, retryAdjacency);
        return retry;
    }

    private static void TraceLoops(LoopSet result, List<Edge> edges, int nodeCount,
        double expectW, double expectH, List<LineSeg?>? sourceLines, out List<(int Edge, int End)>[] adj)
    {
        // Danh sách kề: mỗi nút -> (cạnh, đầu 0/1)
        adj = new List<(int Edge, int End)>[nodeCount];
        for (int i = 0; i < adj.Length; i++) adj[i] = new List<(int, int)>();
        for (int e = 0; e < edges.Count; e++)
        {
            adj[edges[e].N0].Add((e, 0));
            adj[edges[e].N1].Add((e, 1));
        }

        var active = Enumerable.Repeat(true, edges.Count).ToArray();
        var retained = sourceLines == null ? null : RemoveCoincidentLines(result, edges, sourceLines, adj, active);
        var pruned = new bool[edges.Count];
        var degree = adj.Select(a => a.Count).ToArray();
        var leaves = new Queue<int>(Enumerable.Range(0, degree.Length).Where(node => degree[node] <= 1));
        while (leaves.TryDequeue(out int node))
        {
            if (degree[node] > 1) continue;
            foreach (var (edge, _) in adj[node])
            {
                if (!active[edge]) continue;
                active[edge] = false;
                pruned[edge] = true;
                var segment = edges[edge];
                int other = segment.N0 == node ? segment.N1 : segment.N0;
                degree[node]--;
                degree[other]--;
                if (degree[other] <= 1) leaves.Enqueue(other);
            }
        }

        // A separate open stroke can be intentional. Only deduplicate edges of a
        // closed outline, never two strokes along an open chain.
        if (retained != null)
            foreach (var edge in retained)
                if (pruned[edge]) result.Problem = "nét trùng nằm trên đường hở";

        bool junction = false;
        var visited = new bool[nodeCount];
        for (int start = 0; start < nodeCount; start++)
        {
            if (visited[start] || degree[start] == 0) continue;
            var componentEdges = new HashSet<int>();
            var pending = new Queue<int>();
            pending.Enqueue(start);
            visited[start] = true;
            bool branched = false;
            while (pending.TryDequeue(out int current))
            {
                branched |= degree[current] > 2;
                foreach (var (edge, _) in adj[current])
                {
                    if (!active[edge]) continue;
                    componentEdges.Add(edge);
                    var segment = edges[edge];
                    int other = segment.N0 == current ? segment.N1 : segment.N0;
                    if (visited[other]) continue;
                    visited[other] = true;
                    pending.Enqueue(other);
                }
            }
            if (!branched) continue;
            junction = true;
            foreach (int edge in componentEdges) active[edge] = false;
        }
        if (junction) result.Problem = "có điểm giao của hơn 2 đường (đường chồng nhau hoặc cắt nhau)";
        var used = new bool[edges.Count];
        int open = 0;
        var countedPruned = new bool[edges.Count];
        for (int edge = 0; edge < edges.Count; edge++)
        {
            if (!pruned[edge] || countedPruned[edge]) continue;
            open++;
            var pending = new Queue<int>();
            var segment = edges[edge];
            pending.Enqueue(segment.N0);
            countedPruned[edge] = true;
            while (pending.TryDequeue(out int current))
            {
                foreach (var (linkedEdge, _) in adj[current])
                {
                    if (!pruned[linkedEdge] || countedPruned[linkedEdge]) continue;
                    countedPruned[linkedEdge] = true;
                    var linked = edges[linkedEdge];
                    pending.Enqueue(linked.N0 == current ? linked.N1 : linked.N0);
                }
            }
        }
        for (int e0 = 0; e0 < edges.Count; e0++)
        {
            if (!active[e0] || used[e0]) continue;
            var e = edges[e0];
            used[e0] = true;
            var xs = new List<double>(e.Px);
            var ys = new List<double>(e.Py);
            int start = e.N0, cur = e.N1, prev = e0;
            bool ok = true;

            while (cur != start)
            {
                int pick = -1, pickEnd = 0;
                foreach (var (ed, end) in adj[cur])
                {
                    if (ed == prev || !active[ed] || used[ed]) continue;
                    pick = ed; pickEnd = end;
                    break;
                }
                if (pick < 0) { ok = false; break; }

                used[pick] = true;
                var f = edges[pick];
                if (pickEnd == 0)
                {
                    for (int i = 1; i < f.Px.Length; i++) { xs.Add(f.Px[i]); ys.Add(f.Py[i]); }
                    cur = f.N1;
                }
                else
                {
                    for (int i = f.Px.Length - 2; i >= 0; i--) { xs.Add(f.Px[i]); ys.Add(f.Py[i]); }
                    cur = f.N0;
                }
                prev = pick;
            }

            if (ok && xs.Count >= 4)
            {
                xs.RemoveAt(xs.Count - 1); // điểm cuối trùng điểm đầu
                ys.RemoveAt(ys.Count - 1);
                result.Loops.Add((xs.ToArray(), ys.ToArray()));
            }
            else open++;
        }
        result.OpenChains = open;

        // Phân loại độ sâu lồng nhau + diện tích even-odd
        int nl = result.Loops.Count;
        double area = 0;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (int i = 0; i < nl; i++)
        {
            var (xs, ys) = result.Loops[i];
            int depth = 0;
            for (int j = 0; j < nl; j++)
                if (j != i && PointInPoly(xs[0], ys[0], result.Loops[j].X, result.Loops[j].Y)) depth++;

            double a = PolyArea(xs, ys);
            area += depth % 2 == 0 ? a : -a;

            if (depth == 0)
            {
                result.OuterContours++;
                if (nl > 1) (result.OuterLoopIndices ??= []).Add(i);
                foreach (double x in xs) { if (x < minX) minX = x; if (x > maxX) maxX = x; }
                foreach (double y in ys) { if (y < minY) minY = y; if (y > maxY) maxY = y; }
            }
        }

        result.Area = area;
        result.Finish();

        if (nl == 0) { result.Problem ??= "không tìm thấy contour kín nào"; return; }

        double dw = Math.Abs((maxX - minX) - expectW), dh = Math.Abs((maxY - minY) - expectH);
        if (dw > 0.5 || dh > 0.5)
        {
            result.Problem ??= "biên ngoài không kín (hở) nên không khớp hộp bao";
            return;
        }

        result.Reliable = result.Problem == null;
    }

    // Some flat patterns have two straight cuts that cross just before their
    // endpoints. Use the actual intersection in the temporary contour graph.
    // No cut is extended, and the source segments used for export stay intact.
    private static bool JoinCrossingCorners(List<Edge> edges, List<(int Edge, int End)>[] adj,
        List<(double X, double Y)> nodes, Dictionary<(long, long), List<int>> grid)
    {
        const double maxOverrun = 2 * JoinTol;
        const int searchCells = (int)(2 * maxOverrun / JoinTol);
        var ends = new Dictionary<int, (Edge Line, int End)>();
        for (int node = 0; node < adj.Length; node++)
        {
            if (adj[node].Count is not (1 or 2)) continue;
            var (id, end) = adj[node][0];
            // Only a short stroke with a free tip can be ignored. A short
            // chamfer connecting two cuts is part of the contour.
            if (adj[node].Count == 2)
            {
                var (other, tip) = adj[node][1];
                if (IsSpur(edges[id], end)) (id, end) = (other, tip);
                else if (!IsSpur(edges[other], tip)) continue;
            }
            var line = edges[id];
            if (line.Px.Length == 2 && Length(line) > maxOverrun) ends[node] = (line, end);
        }

        static double Length(Edge e) => double.Hypot(e.Px[1] - e.Px[0], e.Py[1] - e.Py[0]);
        bool IsSpur(Edge edge, int end) => edge.Px.Length == 2 &&
            adj[end == 0 ? edge.N1 : edge.N0].Count == 1 && Length(edge) <= maxOverrun;

        var crossings = new List<(int A, int B, double X, double Y)>();
        var matched = new HashSet<int>();
        foreach (var (a, (first, p)) in ends)
        {
            // Both ends may overshoot, so search up to 2 * maxOverrun.
            long gx = (long)Math.Floor(nodes[a].X / JoinTol), gy = (long)Math.Floor(nodes[a].Y / JoinTol);
            for (long ix = gx - searchCells; ix <= gx + searchCells; ix++)
            for (long iy = gy - searchCells; iy <= gy + searchCells; iy++)
            {
                if (!grid.TryGetValue((ix, iy), out var nearby)) continue;
                foreach (int b in nearby)
                {
                    if (b <= a || !ends.TryGetValue(b, out var second)) continue;
                    if (!TryCrossing(first, p, second.Line, second.End, out double x, out double y)) continue;
                    if (!matched.Add(a) || !matched.Add(b)) return false; // ambiguous corner
                    crossings.Add((a, b, x, y));
                }
            }
        }
        foreach (var (a, b, x, y) in crossings)
        {
            var (first, p) = ends[a];
            var (second, q) = ends[b];
            first.Px[p] = second.Px[q] = x;
            first.Py[p] = second.Py[q] = y;
            if (q == 0) second.N0 = a;
            else second.N1 = a;
        }
        return crossings.Count > 0;

        static bool TryCrossing(Edge a, int p, Edge b, int q, out double x, out double y)
        {
            x = y = 0;
            double ax = a.Px[1 - p] - a.Px[p], ay = a.Py[1 - p] - a.Py[p];
            double bx = b.Px[1 - q] - b.Px[q], by = b.Py[1 - q] - b.Py[q];
            double det = ax * by - ay * bx;
            if (!double.IsFinite(det) || det == 0) return false;
            double dx = b.Px[q] - a.Px[p], dy = b.Py[q] - a.Py[p];
            double t = (dx * by - dy * bx) / det, u = (dx * ay - dy * ax) / det;
            if (!(t >= 0 && t < 0.5 && u >= 0 && u < 0.5) ||
                t * Length(a) > maxOverrun || u * Length(b) > maxOverrun) return false;
            x = a.Px[p] + t * ax;
            y = a.Py[p] + t * ay;
            return true;
        }
    }

    /// <summary>Diện tích vật liệu thật của chi tiết (mm²); caller phải từ chối contour không tin cậy.</summary>
    public static double NetArea(DxfShape s)
    {
        var ls = Build(s);
        return ls.Reliable && ls.Area > 0 ? ls.Area : s.Width * s.Height;
    }

    private static double PolyArea(double[] xs, double[] ys)
    {
        double a = 0;
        for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++) a += (xs[j] * ys[i]) - (xs[i] * ys[j]);
        return Math.Abs(a) / 2;
    }

    private static bool PointInPoly(double x, double y, double[] xs, double[] ys)
    {
        bool inside = false;
        for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
            if ((ys[i] > y) != (ys[j] > y) && x < (xs[j] - xs[i]) * (y - ys[i]) / (ys[j] - ys[i]) + xs[i])
                inside = !inside;
        return inside;
    }

    // ---------- Xung đột giữa 2 chi tiết ----------

    /// <summary>
    /// true nếu 2 chi tiết (loop a dịch (ax,ay), loop b dịch (bx,by)) chồng nhau, chứa nhau trong phần vật liệu,
    /// hoặc có khoảng cách nhỏ hơn minGap giữa các đường biên.
    /// </summary>
    public static bool Conflict(LoopSet a, double ax, double ay, LoopSet b, double bx, double by, double minGap)
        => Conflict(a, ax, ay, b, bx, by, minGap, null);

    internal static bool Conflict(LoopSet a, double ax, double ay, LoopSet b, double bx, double by, double minGap,
        NestDiagnostics? diagnostics)
    {
        double g2 = minGap * minGap;
        double dx = bx - ax, dy = by - ay;
        bool boundaryContact = false;

        for (int i = 0; i < a.Loops.Count; i++)
        {
            for (int j = 0; j < b.Loops.Count; j++)
            {
                if (a.LMaxX[i] + minGap < b.LMinX[j] + dx || b.LMaxX[j] + dx + minGap < a.LMinX[i] ||
                    a.LMaxY[i] + minGap < b.LMinY[j] + dy || b.LMaxY[j] + dy + minGap < a.LMinY[i])
                    continue;

                var segsA = a.LoopSegments[i];
                var segsB = b.LoopSegments[j];
                var blocks = b.SegmentBlocks[j];
                int na = segsA.Length, nb = segsB.Length;

                for (int p = 0; p < na; p++)
                {
                    ref readonly var sa = ref segsA[p];
                    double sMinX = sa.MinX - minGap, sMaxX = sa.MaxX + minGap;
                    double sMinY = sa.MinY - minGap, sMaxY = sa.MaxY + minGap;
                    for (int q = 0; q < nb; q++)
                    {
                        if (blocks.Length > 0 && q % LoopSet.BlockSize == 0)
                        {
                            ref readonly var bounds = ref blocks[q / LoopSet.BlockSize];
                            if (bounds.MaxX + dx < sMinX || bounds.MinX + dx > sMaxX ||
                                bounds.MaxY + dy < sMinY || bounds.MinY + dy > sMaxY)
                            {
                                diagnostics?.RecordSkippedSegments(Math.Min(LoopSet.BlockSize, nb - q));
                                q += LoopSet.BlockSize - 1;
                                continue;
                            }
                        }
                        ref readonly var sb = ref segsB[q];
                        if (sb.MaxX + dx < sMinX || sb.MinX + dx > sMaxX ||
                            sb.MaxY + dy < sMinY || sb.MinY + dy > sMaxY) continue;
                        if (SegIntersect(sa.X1, sa.Y1, sa.X2, sa.Y2,
                            sb.X1 + dx, sb.Y1 + dy, sb.X2 + dx, sb.Y2 + dy))
                            return true;
                        if (minGap > 1e-9 && NonCrossingDistanceSquared(sa, sb, dx, dy) <= g2) return true;
                        if (minGap <= 1e-9 && !boundaryContact)
                            boundaryContact = NonCrossingDistanceSquared(sa, sb, dx, dy) <= 1e-20;
                    }
                }
            }
        }

        return HasMaterialOverlap(a, ax, ay, b, bx, by) ||
               HasMaterialOverlap(b, bx, by, a, ax, ay) ||
               (boundaryContact && OverlappingSpans(a, b, dx, dy));
    }

    // Proper crossings have already been excluded. Between successive vertex heights
    // the ordering of edges is then constant, even when corners or whole edges coincide.
    // Pairing scanline crossings by parity preserves holes and disconnected islands.
    private static bool OverlappingSpans(LoopSet a, LoopSet b, double dx, double dy)
    {
        double bottom = Math.Max(a.LMinY.Min(), b.LMinY.Min() + dy);
        double top = Math.Min(a.LMaxY.Max(), b.LMaxY.Max() + dy);
        if (bottom >= top) return false;
        var levels = a.Loops.SelectMany(loop => loop.Y)
            .Concat(b.Loops.SelectMany(loop => loop.Y).Select(y => y + dy))
            .Where(y => y > bottom && y < top).Append(bottom).Append(top).Distinct().Order().ToArray();
        List<double> left = new(), right = new();
        for (int k = 1; k < levels.Length; k++)
        {
            double y = levels[k - 1] + (levels[k] - levels[k - 1]) / 2;
            Crossings(a, y, 0, left);
            Crossings(b, y - dy, dx, right);
            for (int i = 0, j = 0; i + 1 < left.Count && j + 1 < right.Count;)
            {
                if (left[i + 1] <= right[j]) i += 2;
                else if (right[j + 1] <= left[i]) j += 2;
                else return true;
            }
        }
        return false;

        static void Crossings(LoopSet shape, double y, double shift, List<double> xs)
        {
            xs.Clear();
            foreach (var loop in shape.LoopSegments)
                foreach (var edge in loop)
                    if (edge.MinY < y && edge.MaxY > y)
                        xs.Add(shift + edge.X1 + (y - edge.Y1) * edge.Vx / edge.Vy);
            xs.Sort();
        }
    }

    private static bool HasMaterialOverlap(LoopSet source, double sx, double sy, LoopSet other, double ox, double oy)
    {
        foreach (var sample in source.MaterialSamples)
            if (other.ContainsMaterial(sample.X + sx - ox, sample.Y + sy - oy))
                return true;
        return false;
    }

    public static bool ContainsInnerContour(DxfShape shape, double x, double y)
        => ContainsInnerContour(Build(shape), x, y);

    public static bool ContainsInnerContour(LoopSet loops, double x, double y)
    {
        if (loops.Loops.Count < 2) return false;
        var areas = loops.Loops.Select(loop =>
        {
            double area = 0;
            var (xs, ys) = loop;
            for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
                area += xs[j] * ys[i] - xs[i] * ys[j];
            return Math.Abs(area / 2);
        }).ToArray();
        double largest = areas.Max();
        double tolerance = Math.Max(1e-8, largest * 1e-10);
        for (int i = 0; i < areas.Length; i++)
        {
            if (areas[i] >= largest - tolerance) continue;
            var (xs, ys) = loops.Loops[i];
            if (PointInPoly(x, y, xs, ys)) return true;
        }
        return false;
    }

    private static double NonCrossingDistanceSquared(in LoopSegment sa, in LoopSegment sb, double dx, double dy)
    {
        double bx1 = sb.X1 + dx, by1 = sb.Y1 + dy;
        double bx2 = sb.X2 + dx, by2 = sb.Y2 + dy;
        return Math.Min(
            Math.Min(PtSeg2Shifted(sa.X1, sa.Y1, sb, dx, dy), PtSeg2Shifted(sa.X2, sa.Y2, sb, dx, dy)),
            Math.Min(PtSeg2(bx1, by1, sa), PtSeg2(bx2, by2, sa)));
    }

    private static double PtSeg2(double px, double py, in LoopSegment seg)
    {
        double len2 = seg.Len2;
        double t = len2 < 1e-18 ? 0 : Math.Clamp(((px - seg.X1) * seg.Vx + (py - seg.Y1) * seg.Vy) / len2, 0, 1);
        double qx = seg.X1 + t * seg.Vx - px, qy = seg.Y1 + t * seg.Vy - py;
        return qx * qx + qy * qy;
    }

    private static double PtSeg2Shifted(double px, double py, in LoopSegment seg, double dx, double dy)
    {
        double sx1 = seg.X1 + dx, sy1 = seg.Y1 + dy;
        double len2 = seg.Len2;
        double t = len2 < 1e-18 ? 0 : Math.Clamp(((px - sx1) * seg.Vx + (py - sy1) * seg.Vy) / len2, 0, 1);
        double qx = sx1 + t * seg.Vx - px, qy = sy1 + t * seg.Vy - py;
        return qx * qx + qy * qy;
    }

    private static bool SegIntersect(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        double d1 = Orient(cx, cy, dx, dy, ax, ay), d2 = Orient(cx, cy, dx, dy, bx, by);
        double d3 = Orient(ax, ay, bx, by, cx, cy), d4 = Orient(ax, ay, bx, by, dx, dy);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    private static double Orient(double ax, double ay, double bx, double by, double px, double py) =>
        (bx - ax) * (py - ay) - (by - ay) * (px - ax);
}
