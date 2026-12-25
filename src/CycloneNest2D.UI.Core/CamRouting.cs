using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

public enum CamMotion { Travel, Mark, Cut, Joint, LeadIn, LeadOut, Shared }

public sealed record CamMove(CamMotion Kind, string PathId, PathPoint From, PathPoint To)
{
    public double Length => double.Hypot(To.X - From.X, To.Y - From.Y);
}

/// <summary>Đường chạy xem trước trên tấm (mm). Joint và Travel là chuyển động tắt tia.</summary>
public static partial class CamRouting
{
    private const double Epsilon = 1e-7;

    // Null means the other contour has already cut this span.
    private readonly record struct Interval(double Start, double End, CamMotion? Kind);
    private readonly record struct Piece(PathPoint From, PathPoint To, CamMotion? Kind);

    public static IReadOnlyList<CamMove> Build(IReadOnlyList<CamPath> paths,
        IReadOnlyDictionary<string, CamPathEdit> edits, IReadOnlyList<CamEdge> enabled,
        CancellationToken token = default)
    {
        var shared = SharedIntervals(paths, enabled);
        var moves = new List<CamMove>();
        PathPoint head = (0, 0);
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (!edits.TryGetValue(path.Id, out var edit)) edit = new CamPathEdit(path.Id, 0, false);
            if (edit.Id != path.Id || edit.Start is not (>= 0 and <= 1))
                throw new InvalidDataException("Điểm bắt đầu đường gia công không hợp lệ.");

            void Move(CamMotion kind, PathPoint from, PathPoint to)
            {
                if (double.Hypot(to.X - from.X, to.Y - from.Y) <= Epsilon) return;
                // Connect only to an actual movement. A skipped shared edge at
                // the start or end must not force a detour to the old seam.
                if (double.Hypot(head.X - from.X, head.Y - from.Y) > Epsilon)
                    moves.Add(new CamMove(CamMotion.Travel, path.Id, head, from));
                moves.Add(new CamMove(kind, path.Id, from, to));
                head = to;
            }

            void Lead(bool incoming)
            {
                var points = CamTechnology.LeadPoints(path, edit, incoming);
                for (int i = 1; i < points.Count; i++)
                    Move(incoming ? CamMotion.LeadIn : CamMotion.LeadOut, points[i - 1], points[i]);
            }

            if (edit.LeadIn != null) Lead(true);
            var intervals = shared.GetValueOrDefault(path.Id) ?? [];
            AddJoints(path, edit, intervals);
            var pieces = Split(path, edit.Start * path.Length, intervals, out int start);
            for (int i = 0; i < pieces.Count; i++)
            {
                int index = edit.Reversed ? start + pieces.Count - i - 1 : start + i;
                var piece = pieces[index % pieces.Count];
                if (piece.Kind is not { } kind) continue;
                if (edit.Reversed) Move(kind, piece.To, piece.From);
                else Move(kind, piece.From, piece.To);
            }
            if (edit.LeadOut != null) Lead(false);
        }
        return moves.AsReadOnly();
    }

    private static Dictionary<string, List<Interval>> SharedIntervals(
        IReadOnlyList<CamPath> paths, IReadOnlyList<CamEdge> enabled)
    {
        var result = new Dictionary<string, List<Interval>>(StringComparer.Ordinal);
        if (enabled.Count == 0) return result;
        var order = paths.Select((path, index) => (path.Id, index)).ToDictionary(p => p.Id, p => p.index);
        foreach (var edge in enabled)
        {
            if (!order.TryGetValue(edge.FirstId, out int first) || !order.TryGetValue(edge.SecondId, out int second)
                || first == second || !double.IsFinite(edge.Length) || edge.Length <= Epsilon)
                throw new InvalidDataException("Cạnh chung không khớp với các đường gia công.");

            void Add(int index, double offset, bool owner)
            {
                var path = paths[index];
                if (path.Kind != CamPathKind.Outer || !double.IsFinite(offset) ||
                    offset < 0 || offset + edge.Length > path.Length + Epsilon)
                    throw new InvalidDataException("Cạnh chung nằm ngoài biên cắt.");
                if (!result.TryGetValue(path.Id, out var spans)) result.Add(path.Id, spans = []);
                spans.Add(new Interval(offset, offset + edge.Length, owner ? CamMotion.Shared : null));
            }

            Add(first, edge.FirstOffset, first < second);
            Add(second, edge.SecondOffset, second < first);
        }
        return result;
    }

    private static void AddJoints(CamPath path, CamPathEdit edit, List<Interval> intervals)
    {
        if (edit.Joints == null) return;
        foreach (var joint in edit.Joints)
        {
            if (!path.IsClosed || path.Kind == CamPathKind.Mark || joint.Fraction is not (>= 0 and <= 1)
                || !(joint.Width > 0 && joint.Width < path.Length))
                throw new InvalidDataException("Vị trí hoặc chiều rộng M-Joint không hợp lệ.");
            double center = joint.Fraction * path.Length;
            double start = center - joint.Width / 2, end = center + joint.Width / 2;
            if (start < 0) intervals.Add(new Interval(path.Length + start, path.Length, CamMotion.Joint));
            if (end > path.Length) intervals.Add(new Interval(0, end - path.Length, CamMotion.Joint));
            intervals.Add(new Interval(Math.Max(0, start), Math.Min(path.Length, end), CamMotion.Joint));
        }
    }

    // Split once in the original arclength coordinate system. Rotating and
    // reversing the traversal then leaves all physical gaps and edges fixed.
    private static List<Piece> Split(CamPath path, double start, List<Interval> intervals, out int startIndex)
    {
        intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
        var breaks = new List<double>(intervals.Count * 2 + 1) { start };
        double previousEnd = 0;
        foreach (var interval in intervals)
        {
            if (interval.Start < previousEnd - Epsilon)
                throw new InvalidDataException("Các khoảng M-Joint hoặc cạnh chung chồng lên nhau.");
            breaks.Add(interval.Start);
            breaks.Add(interval.End);
            previousEnd = interval.End;
        }
        breaks.Sort();
        var points = path.Points;
        var pieces = new List<Piece>(points.Count + breaks.Count);
        var normal = path.Kind == CamPathKind.Mark ? CamMotion.Mark : CamMotion.Cut;
        int nextBreak = 0, current = 0;
        startIndex = 0;
        double offset = 0;
        for (int i = 0; i < points.Count - (path.IsClosed ? 0 : 1); i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            double length = double.Hypot(b.X - a.X, b.Y - a.Y);
            double end = offset + length;
            var from = a;
            double cursor = offset;
            while (cursor < end - Epsilon)
            {
                while (nextBreak < breaks.Count && breaks[nextBreak] <= cursor + Epsilon) nextBreak++;
                double next = nextBreak < breaks.Count && breaks[nextBreak] < end - Epsilon
                    ? breaks[nextBreak] : end;
                double t = (next - offset) / length;
                PathPoint to = next == end ? b : (a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y));
                while (current < intervals.Count && intervals[current].End <= cursor + Epsilon) current++;
                var kind = current < intervals.Count && intervals[current].Start <= cursor + Epsilon
                    ? intervals[current].Kind : normal;
                if (Math.Abs(cursor - start) <= Epsilon) startIndex = pieces.Count;
                pieces.Add(new Piece(from, to, kind));
                from = to;
                cursor = next;
            }
            offset = end;
        }
        return pieces;
    }
}
