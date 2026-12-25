using System.Runtime.CompilerServices;

namespace CycloneNest2D.UI;

/// <summary>Công nghệ trên đường xem trước. Vị trí theo vòng gốc, kích thước tính bằng mm.</summary>
public static partial class CamTechnology
{
    public const int MaxJoints = 1000;
    private const double Epsilon = 1e-7;

    // A path is immutable. Keep its metrics for repeated edits and broad-phase lead checks,
    // without holding onto sheets discarded by the editor.
    private static readonly ConditionalWeakTable<CamPath, Metrics> Cache = new();
    private static Metrics Measure(CamPath path) => Cache.GetValue(path, static p => new Metrics(p));

    private sealed class Metrics
    {
        public readonly double MinX, MinY, MaxX, MaxY;
        public readonly double Area2;
        public readonly double[] Offsets;
        public readonly List<double> Corners = [];
        public readonly bool Degenerate;

        public Metrics(CamPath path)
        {
            var p = path.Points;
            MinX = MaxX = p[0].X;
            MinY = MaxY = p[0].Y;
            Offsets = new double[p.Count + 1];
            for (int i = 0; i < p.Count; i++)
            {
                var a = p[i];
                var b = p[(i + 1) % p.Count];
                MinX = Math.Min(MinX, a.X);
                MinY = Math.Min(MinY, a.Y);
                MaxX = Math.Max(MaxX, a.X);
                MaxY = Math.Max(MaxY, a.Y);
                if (!path.IsClosed) continue;
                double length = double.Hypot(b.X - a.X, b.Y - a.Y);
                Offsets[i + 1] = Offsets[i] + length;
                if (length <= Epsilon) Degenerate = true;
                Area2 += (a.X - p[0].X) * (b.Y - p[0].Y) - (b.X - p[0].X) * (a.Y - p[0].Y);
                var prev = p[(i + p.Count - 1) % p.Count];
                double dx = a.X - prev.X, dy = a.Y - prev.Y;
                // A turn greater than 45° is a corner. A sampled circle can have just eight chords.
                if (dx * (b.X - a.X) + dy * (b.Y - a.Y) < (Math.Sqrt(0.5) - 1e-12) * length * double.Hypot(dx, dy))
                    Corners.Add(Offsets[i]);
            }
        }
    }

    private static string? CheckContour(CamPath path, double start)
    {
        if (!path.IsClosed || path.Kind is not (CamPathKind.Outer or CamPathKind.Hole))
            return "Hãy chọn một đường Cut kín (biên ngoài hoặc lỗ).";
        if (start is not (>= 0 and <= 1)) return "Vị trí điểm đầu không hợp lệ.";
        var metrics = Measure(path);
        return metrics.Degenerate || !double.IsFinite(metrics.Area2) || Math.Abs(metrics.Area2) <= Epsilon * Epsilon
            ? "Biên cắt bị suy biến. Hãy kiểm tra lại bản vẽ." : null;
    }

    /// <summary>Chia đều theo chu vi, dịch cả dãy để khoảng cách nhỏ nhất tới góc và điểm đầu lớn nhất.</summary>
    public static IReadOnlyList<CamJoint> Distribute(CamPath path, double start, int count, double width,
        IReadOnlyList<CamEdge>? shared = null)
    {
        if (CheckContour(path, start) is { } problem) throw new InvalidDataException(problem);
        if (count is < 1 or > MaxJoints)
            throw new InvalidDataException($"Số M-Joint phải từ 1 đến {MaxJoints}.");
        if (!double.IsFinite(width) || width <= Epsilon)
            throw new InvalidDataException("Bề rộng M-Joint phải dương, tính bằng mm.");

        // Project corners, start and shared spans onto one pitch. Leave the largest
        // possible clearance while keeping all points equally spaced.
        double pitch = path.Length / count;
        double origin = start * path.Length;
        var forbidden = new List<(double Begin, double End)> { (0, 0), (pitch, pitch) };
        foreach (double corner in Measure(path).Corners)
        {
            double point = (corner - origin + path.Length) % pitch;
            forbidden.Add((point, point));
        }
        if (shared != null)
        {
            foreach (var edge in shared)
            {
                if (edge.FirstId != path.Id && edge.SecondId != path.Id) continue;
                double offset = edge.FirstId == path.Id ? edge.FirstOffset : edge.SecondOffset;
                double begin = (offset - origin + path.Length) % pitch;
                double end = begin + edge.Length;
                forbidden.Add((begin, Math.Min(end, pitch)));
                if (end > pitch) forbidden.Add((0, Math.Min(end - pitch, pitch)));
            }
        }
        forbidden.Sort();
        double span = 0, phase = 0, cursor = 0;
        foreach (var blocked in forbidden)
        {
            double gap = blocked.Begin - cursor;
            if (gap > span) (span, phase) = (gap, cursor + gap / 2);
            cursor = Math.Max(cursor, blocked.End);
        }
        if (span <= width + 2 * Epsilon)
            throw new InvalidDataException("Không đủ chỗ chia đều M-Joint tránh điểm đầu, góc và cạnh chung. Hãy giảm số lượng hoặc bề rộng.");

        var result = new CamJoint[count];
        for (int i = 0; i < count; i++)
            result[i] = new CamJoint((origin + phase + i * pitch) % path.Length / path.Length, width);
        Array.Sort(result, static (a, b) => a.Fraction.CompareTo(b.Fraction));
        if (CheckJoints(path, start, result) is { } error) throw new InvalidDataException(error);
        return Array.AsReadOnly(result);
    }

    /// <summary>Kiểm tra cả khe vắt qua mốc 0 của vòng khi đã chuyển điểm đầu.</summary>
    public static string? CheckJoints(CamPath path, double start, IReadOnlyList<CamJoint> joints)
    {
        if (joints.Count == 0) return null;
        if (CheckContour(path, start) is { } problem) return problem;
        if (joints.Count > MaxJoints) return $"Mỗi đường chỉ nhận tối đa {MaxJoints} M-Joint.";
        if (joints.Any(j => j == null || j.Fraction is not (>= 0 and < 1) ||
                            !double.IsFinite(j.Width) || j.Width <= Epsilon || j.Width >= path.Length))
            return "Kiểm tra vị trí và bề rộng M-Joint. Bề rộng phải dương và nhỏ hơn chu vi.";

        var ordered = joints.OrderBy(j => j.Fraction).ToArray();
        var corners = Measure(path).Corners;
        for (int i = 0; i < ordered.Length; i++)
        {
            var joint = ordered[i];
            double center = path.Length * joint.Fraction;
            double radius = joint.Width / 2 + Epsilon;
            double distance = Math.Abs(center - start * path.Length);
            if (Math.Min(distance, path.Length - distance) <= radius)
                return "M-Joint chạm điểm đầu. Hãy dời điểm đầu hoặc M-Joint.";
            var next = ordered[(i + 1) % ordered.Length];
            double spacing = path.Length * (next.Fraction - joint.Fraction + (i == ordered.Length - 1 ? 1 : 0));
            if (spacing <= radius + next.Width / 2)
                return "Các M-Joint chạm hoặc chồng nhau. Hãy dời hoặc thu hẹp M-Joint.";
            if (corners.Count == 0) continue;
            int pos = corners.BinarySearch(center);
            if (pos < 0) pos = ~pos;
            double before = pos > 0 ? corners[pos - 1] : corners[^1] - path.Length;
            double after = pos < corners.Count ? corners[pos] : corners[0] + path.Length;
            if (Math.Min(center - before, after - center) <= radius)
                return "M-Joint chạm góc của biên cắt. Hãy dời ra xa góc hoặc giảm bề rộng.";
        }
        return null;
    }
}
