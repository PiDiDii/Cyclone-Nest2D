using System.Diagnostics;
using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

public enum CamOptimizationMode { Quick, Advanced, Annealing }
public sealed record CamRouteMetrics(double Travel, double Cutting, int Pierces);
public sealed record CamOptimizationRequest(int Revision, IReadOnlyList<CamPath> Paths,
    IReadOnlyDictionary<string, CamPathEdit> Edits, IReadOnlyList<CamEdge> Shared, double Width, double Height);
public sealed record CamOptimizationResult(int Revision, IReadOnlyList<CamPath> Paths,
    IReadOnlyDictionary<string, CamPathEdit> Edits, CamRouteMetrics Before, CamRouteMetrics After,
    bool Changed, string Message);

/// <summary>Bounded, deterministic route search. All lengths come from the same route used for export.</summary>
public static partial class CamOptimizer
{
    private const double Eps = 1e-7;
    private sealed record Stop(PathPoint Entry, PathPoint Exit);

    public static CamRouteMetrics Measure(IReadOnlyList<CamPath> paths,
        IReadOnlyDictionary<string, CamPathEdit> edits, IReadOnlyList<CamEdge> shared, CancellationToken token = default)
    {
        double travel = 0, cutting = 0;
        int pierces = 0;
        bool on = false;
        string? last = null;
        foreach (var move in CamRouting.Build(paths, edits, shared, token))
        {
            token.ThrowIfCancellationRequested();
            if (move.Kind == CamMotion.Travel || move.Kind == CamMotion.Joint || move.Kind == CamMotion.Mark)
            {
                if (move.Kind == CamMotion.Travel) travel += move.Length;
                on = false;
                continue;
            }
            if (!on || last != move.PathId) pierces++;
            cutting += move.Length;
            on = true;
            last = move.PathId;
        }
        return new(travel, cutting, pierces);
    }

    public static CamOptimizationResult Run(CamOptimizationRequest request, CamOptimizationMode mode,
        CancellationToken token = default)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        token.ThrowIfCancellationRequested();
        var paths = request.Paths;
        var edits = request.Edits;
        var before = Measure(paths, edits, request.Shared, token);
        var localBudget = mode == CamOptimizationMode.Quick ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(8);
        var budget = mode == CamOptimizationMode.Annealing ? TimeSpan.FromSeconds(16) : localBudget;
        var constraints = new CamOrderConstraints(paths, request.Shared, token);
        var clock = Stopwatch.StartNew();
        int n = paths.Count;
        var original = Enumerable.Range(0, n).ToArray();
        var pinned = original.Where(i => edits[paths[i].Id].OrderLocked).ToHashSet();
        var stops = paths.Select(p => Endpoint(p, edits[p.Id])).ToArray();
        bool Allows(int[] order) => constraints.Allows(order) && pinned.All(i => order[i] == i);

        int[] bestOrder = original;
        IReadOnlyDictionary<string, CamPathEdit> bestEdits = edits;
        CamRouteMetrics best = before;
        bool originalValid = Allows(original);
        bool haveValid = originalValid;

        void Consider(int[] order, IReadOnlyDictionary<string, CamPathEdit> candidate)
        {
            if (!Allows(order)) return;
            var ordered = order.Select(i => paths[i]).ToArray();
            if (!ReferenceEquals(candidate, edits) && CamEditor.CheckLeadPairs(ordered, candidate, token) != null) return;
            CamRouteMetrics metric;
            try { metric = Measure(ordered, candidate, request.Shared, token); }
            catch (InvalidDataException) { return; }
            if (metric.Pierces > before.Pierces) return;
            if (!haveValid || metric.Travel < best.Travel - Eps ||
                Math.Abs(metric.Travel - best.Travel) <= Eps && metric.Pierces < best.Pierces)
            {
                bestOrder = order.ToArray();
                bestEdits = candidate;
                best = metric;
                haveValid = true;
            }
        }

        // Choose the nearest available contour, respecting precedence and pinned slots.
        int[]? greedy = Greedy(paths, stops, constraints, pinned, clock, budget, token);
        if (greedy != null) Consider(greedy, edits);
        if (!haveValid)
        {
            // Stable topological order can retain shared-edge ownership when
            // nearest-first would introduce extra pierces.
            var stable = Greedy(paths, stops, constraints, pinned, clock, budget, token, stable: true);
            if (stable != null) Consider(stable, edits);
        }
        if (mode != CamOptimizationMode.Quick && haveValid && clock.Elapsed < localBudget)
        {
            // Improve the best feasible order with 2-opt and single-contour insertion.
            int[] order = bestOrder.ToArray();
            double cost = Proxy(order, stops);
            var random = new Random(1729);
            var forward = new double[n];
            var reverse = new double[n];
            void Prefix()
            {
                for (int k = 0; k + 1 < n; k++)
                {
                    forward[k + 1] = forward[k] + Edge(order[k], order[k + 1]);
                    reverse[k + 1] = reverse[k] + Edge(order[k + 1], order[k]);
                }
            }
            double Edge(int a, int b) => b < 0 ? 0 :
                Distance(a < 0 ? (0, 0) : stops[a].Exit, stops[b].Entry);
            Prefix();
            int misses = 0;
            int maxMisses = Math.Max(100, Math.Min(2000, n * 4));
            for (int evaluation = 0; n > 1 && evaluation < 20000 &&
                misses < maxMisses && clock.Elapsed < localBudget; evaluation++, misses++)
            {
                if ((evaluation & 127) == 0) token.ThrowIfCancellationRequested();
                int i = random.Next(n), j = random.Next(n);
                if (i == j) continue;
                bool twoOpt = (evaluation & 1) == 0;
                double delta;
                if (twoOpt)
                {
                    if (i > j) (i, j) = (j, i);
                    int left = i == 0 ? -1 : order[i - 1];
                    int right = j + 1 == n ? -1 : order[j + 1];
                    delta = Edge(left, order[j]) + Edge(order[i], right) -
                        Edge(left, order[i]) - Edge(order[j], right) +
                        (reverse[j] - reverse[i]) - (forward[j] - forward[i]);
                }
                else
                {
                    int item = order[i], left = i == 0 ? -1 : order[i - 1],
                        right = i + 1 == n ? -1 : order[i + 1];
                    int Reduced(int k) => k < i ? order[k] : order[k + 1];
                    int insertLeft = j == 0 ? -1 : Reduced(j - 1);
                    int insertRight = j == n - 1 ? -1 : Reduced(j);
                    delta = Edge(left, right) - Edge(left, item) - Edge(item, right) +
                        Edge(insertLeft, item) + Edge(item, insertRight) - Edge(insertLeft, insertRight);
                }
                if (delta >= -Eps) continue;
                var candidate = order.ToArray();
                if (twoOpt) Array.Reverse(candidate, i, j - i + 1);
                else
                {
                    var list = candidate.ToList();
                    int item = list[i];
                    list.RemoveAt(i);
                    list.Insert(j, item);
                    candidate = list.ToArray();
                }
                if (!Allows(candidate)) continue;
                double value = Proxy(candidate, stops);
                if (value >= cost - Eps) continue;
                (order, cost, misses) = (candidate, value, 0);
                Prefix();
            }
            Consider(order, edits);

            // Refine entry points and direction with the current leads and joints.
            // Each proposed edit is checked against the sheet, contours and shared edges.
            order = bestOrder.ToArray();
            var refined = bestEdits.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var endpoints = paths.Select(p => Endpoint(p, refined[p.Id])).ToArray();
            for (int pos = 0; pos < n && clock.Elapsed < localBudget; pos++)
            {
                token.ThrowIfCancellationRequested();
                int index = order[pos];
                var path = paths[index];
                var current = refined[path.Id];
                if (current.StartLocked) continue;
                double localBest = LocalCost(pos, order, endpoints);
                CamPathEdit chosen = current;
                Stop chosenStop = endpoints[index];
                foreach (var candidate in Alternatives(path, current))
                {
                    if (clock.Elapsed >= localBudget) break;
                    var stop = Endpoint(path, candidate);
                    endpoints[index] = stop;
                    double value = LocalCost(pos, order, endpoints);
                    endpoints[index] = chosenStop;
                    if (value >= localBest - Eps ||
                        CamEditor.CheckPath(path, candidate, request.Shared, paths, request.Width, request.Height) != null)
                        continue;
                    (chosen, chosenStop, localBest) = (candidate, stop, value);
                }
                refined[path.Id] = chosen;
                endpoints[index] = chosenStop;
            }
            Consider(order, refined);
        }
        if (mode == CamOptimizationMode.Annealing && haveValid && clock.Elapsed < budget)
        {
            var endpoints = paths.Select(p => Endpoint(p, bestEdits[p.Id])).ToArray();
            var candidate = Anneal(bestOrder, endpoints, Allows, clock, budget, token);
            Consider(candidate, bestEdits);
        }
        token.ThrowIfCancellationRequested();
        bool changed = haveValid && (!bestOrder.SequenceEqual(original) ||
            paths.Any(p => bestEdits[p.Id] != edits[p.Id]));
        string message = !haveValid ? "Chưa tìm được thứ tự đáp ứng quan hệ bao và vị trí đã khóa."
            : changed && !originalValid ? "Thứ tự hiện tại vi phạm quan hệ bao. Phương án đề xuất đã đáp ứng quan hệ này."
            : changed ? "Đã tìm được phương án hợp lệ." : "Giữ phương án hiện tại.";
        return new(request.Revision, bestOrder.Select(i => paths[i]).ToArray(), bestEdits,
            before, best, changed, message);
    }

    private static Stop Endpoint(CamPath path, CamPathEdit edit)
    {
        var start = CamGeometry.PointAt(path, edit.Start);
        var end = path.IsClosed ? start : CamGeometry.PointAt(path, edit.Reversed ? 0 : 1);
        return new(edit.LeadIn == null ? start : CamTechnology.LeadPoints(path, edit, true)[0],
            edit.LeadOut == null ? end : CamTechnology.LeadPoints(path, edit, false)[^1]);
    }

    private static IEnumerable<CamPathEdit> Alternatives(CamPath path, CamPathEdit edit)
    {
        if (!path.IsClosed)
        {
            yield return edit with { Reversed = !edit.Reversed, Start = edit.Reversed ? 0 : 1 };
            yield break;
        }
        yield return edit with { Reversed = !edit.Reversed };
        if (path.SourceCircle != null)
        {
            // Keep the start on a sampled circle vertex so preview and native
            // circular export agree on the physical entry point.
            double offset = 0;
            for (int i = 0; i < path.Points.Count; i++)
            {
                if (i > 0 && i % Math.Max(1, path.Points.Count / 12) == 0)
                {
                    double start = offset / path.Length;
                    yield return edit with { Start = start };
                    yield return edit with { Start = start, Reversed = !edit.Reversed };
                }
                offset += Distance(path.Points[i], path.Points[(i + 1) % path.Points.Count]);
            }
            yield break;
        }
        for (int i = 0; i < 12; i++)
        {
            double start = (double)i / 12;
            if (Math.Abs(start - edit.Start) <= Eps) continue;
            yield return edit with { Start = start };
            yield return edit with { Start = start, Reversed = !edit.Reversed };
        }
    }

    private static double Distance(PathPoint a, PathPoint b) => double.Hypot(a.X - b.X, a.Y - b.Y);
    private static double Proxy(int[] order, Stop[] stops)
    {
        double result = 0;
        PathPoint head = (0, 0);
        foreach (int i in order) { result += Distance(head, stops[i].Entry); head = stops[i].Exit; }
        return result;
    }
    private static double LocalCost(int pos, int[] order, Stop[] stops) =>
        Distance(pos == 0 ? (0, 0) : stops[order[pos - 1]].Exit, stops[order[pos]].Entry) +
        (pos + 1 == order.Length ? 0 : Distance(stops[order[pos]].Exit, stops[order[pos + 1]].Entry));

    private static int[]? Greedy(IReadOnlyList<CamPath> paths, Stop[] stops, CamOrderConstraints constraints,
        HashSet<int> pinned, Stopwatch clock, TimeSpan budget, CancellationToken token, bool stable = false)
    {
        int n = paths.Count;
        var indegree = constraints.Indegree.ToArray();
        var used = new bool[n];
        var order = new int[n];
        var ready = Enumerable.Range(0, 3).Select(_ => new SortedSet<(double X, int Index)>()).ToArray();
        var stableReady = new SortedSet<int>();
        void Add(int i)
        {
            if (pinned.Contains(i)) return;
            ready[(int)paths[i].Kind].Add((stops[i].Entry.X, i));
            stableReady.Add(i);
        }
        for (int i = 0; i < n; i++) if (indegree[i] == 0) Add(i);
        PathPoint head = (0, 0);
        for (int pos = 0; pos < n; pos++)
        {
            token.ThrowIfCancellationRequested();
            if (clock.Elapsed >= budget) return null;
            int best = -1;
            if (pinned.Contains(pos))
            {
                if (!used[pos] && indegree[pos] == 0) best = pos;
            }
            else if (stable) best = stableReady.Count == 0 ? -1 : stableReady.Min;
            else
            {
                var candidates = ready.FirstOrDefault(set => set.Count != 0);
                if (candidates != null)
                {
                    double distance = double.PositiveInfinity;
                    Search(candidates.GetViewBetween((head.X, int.MinValue), (double.PositiveInfinity, int.MaxValue)));
                    Search(candidates.GetViewBetween((double.NegativeInfinity, int.MinValue), (head.X, int.MinValue)).Reverse());
                    void Search(IEnumerable<(double X, int Index)> side)
                    {
                        foreach (var item in side)
                        {
                            if (Math.Abs(item.X - head.X) > distance + Eps) break;
                            double d = Distance(head, stops[item.Index].Entry);
                            if (d < distance - Eps || Math.Abs(d - distance) <= Eps && item.Index < best)
                                (best, distance) = (item.Index, d);
                        }
                    }
                }
            }
            if (best < 0) return null;
            order[pos] = best;
            used[best] = true;
            ready[(int)paths[best].Kind].Remove((stops[best].Entry.X, best));
            stableReady.Remove(best);
            head = stops[best].Exit;
            foreach (int next in constraints.Successors[best]) if (--indegree[next] == 0) Add(next);
        }
        return order;
    }
}
