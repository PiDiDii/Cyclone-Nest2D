using CycloneNest2D.Core;
using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

public static partial class CamTechnology
{
    internal static bool IsValidLead(CamLead lead) =>
        lead.Angle is > 0 and <= 180 && double.IsFinite(lead.Length) && double.IsFinite(lead.Radius) &&
        (lead.Kind == CamLeadKind.Straight && lead.Length > Epsilon ||
         lead.Kind == CamLeadKind.Arc && lead.Radius > Epsilon);

    /// <summary>Đường theo chiều di chuyển, gồm cả điểm nối biên. Góc tính bằng độ.</summary>
    public static IReadOnlyList<PathPoint> LeadPoints(CamPath path, CamPathEdit edit, bool incoming)
    {
        if ((incoming ? edit.LeadIn : edit.LeadOut) is not { } lead) return [];
        var points = BuildLead(path, edit, incoming, lead, out _);
        if (incoming) Array.Reverse(points);
        return points;
    }

    internal static ArcSeg? LeadArc(CamPath path, CamPathEdit edit, bool incoming)
    {
        if ((incoming ? edit.LeadIn : edit.LeadOut) is not { Kind: CamLeadKind.Arc } lead) return null;
        BuildLead(path, edit, incoming, lead, out var arc);
        return arc;
    }

    // Build in the direction away from the join, for both incoming and outgoing leads.
    private static PathPoint[] BuildLead(CamPath path, CamPathEdit edit, bool incoming, CamLead lead, out ArcSeg? arc)
    {
        if (CheckContour(path, edit.Start) is { } problem) throw new InvalidDataException(problem);
        if (!IsValidLead(lead))
            throw new InvalidDataException("Chiều dài râu thẳng hoặc bán kính cung phải dương. Góc phải lớn hơn 0° và tối đa 180°.");
        var join = CamGeometry.PointAt(path, edit.Start);
        var (along, normal) = Frame(path, edit.Start, incoming != edit.Reversed);
        double angle = lead.Angle * Math.PI / 180;
        arc = null;
        PathPoint[] points;
        if (lead.Kind == CamLeadKind.Straight)
        {
            var (sin, cos) = Math.SinCos(angle);
            points = [join, (join.X + lead.Length * (along.X * cos + normal.X * sin),
                             join.Y + lead.Length * (along.Y * cos + normal.Y * sin))];
        }
        else
        {
            // The center is always on the scrap side. Sample with the Cut/Mark chord tolerance.
            arc = new ArcSeg(join.X + normal.X * lead.Radius, join.Y + normal.Y * lead.Radius,
                lead.Radius, Math.Atan2(-normal.Y, -normal.X),
                Math.CopySign(angle, along.X * normal.Y - along.Y * normal.X));
            points = ShapeOps.SampleCamMark(arc).Points;
            points[0] = join;
        }
        if (points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)) ||
            double.Hypot(join.X - points[^1].X, join.Y - points[^1].Y) <= Epsilon)
            throw new InvalidDataException("Râu cắt quá ngắn hoặc tọa độ không hợp lệ. Hãy kiểm tra lại thông số.");
        return points;
    }

    private static (PathPoint Along, PathPoint Normal) Frame(CamPath path, double start, bool backward)
    {
        var p = path.Points;
        var metrics = Measure(path);
        double side = (metrics.Area2 > 0) == (path.Kind == CamPathKind.Hole) ? 1 : -1;
        double offset = start * path.Length;
        int index = Array.BinarySearch(metrics.Offsets, offset);
        if (index < 0) index = ~index;
        if (index > 0 && offset - metrics.Offsets[index - 1] <= Epsilon) index--;
        int segment = index - 1;
        if (Math.Abs(offset - metrics.Offsets[index]) <= Epsilon)
        {
            // At a vertex choose the incident tangent whose extension faces scrap.
            // This also works at the first vertex of a tessellated circular hole.
            index %= p.Count;
            int previous = (index + p.Count - 1) % p.Count;
            var a = p[previous];
            var b = p[index];
            var c = p[(index + 1) % p.Count];
            double turn = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
            segment = backward == (turn * side > 0) ? previous : index;
        }
        var from = p[segment];
        var to = p[(segment + 1) % p.Count];
        double length = double.Hypot(to.X - from.X, to.Y - from.Y);
        double x = (to.X - from.X) / length, y = (to.Y - from.Y) / length;
        return (backward ? (-x, -y) : (x, y), (-y * side, x * side));
    }

    public static string? CheckLeads(CamPath path, CamPathEdit edit, IReadOnlyList<CamPath> paths,
        double width, double height)
    {
        if (edit.LeadIn == null && edit.LeadOut == null) return null;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return "Kích thước tấm không hợp lệ.";
        return Check(edit.LeadIn, true) ?? Check(edit.LeadOut, false);

        string? Check(CamLead? lead, bool incoming)
        {
            if (lead == null) return null;
            PathPoint[] points;
            ArcSeg? arc;
            try { points = BuildLead(path, edit, incoming, lead, out arc); }
            catch (InvalidDataException ex) { return ex.Message; }
            string name = incoming ? "Râu vào" : "Râu ra";
            double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
            double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
            // An extremum can fall between preview chords, including near the sheet edge.
            if (arc != null)
            {
                if (OnSweep(arc, points, -1, 0)) minX = arc.Cx - arc.R;
                if (OnSweep(arc, points, 1, 0)) maxX = arc.Cx + arc.R;
                if (OnSweep(arc, points, 0, -1)) minY = arc.Cy - arc.R;
                if (OnSweep(arc, points, 0, 1)) maxY = arc.Cy + arc.R;
            }
            if (minX < -Epsilon || minY < -Epsilon || maxX > width + Epsilon || maxY > height + Epsilon)
                return $"{name} vượt mép tấm. Hãy đổi điểm đầu hoặc giảm kích thước râu.";
            if (Intersects(path, points, arc, true) || Inside(path, points[^1]) != (path.Kind == CamPathKind.Hole))
                return $"{name} chạm lại biên hoặc đi vào vật liệu. Hãy đổi điểm đầu hoặc góc râu.";

            // If the tip lies in a nested island, count the enclosing loops per part.
            // A hole cancels its enclosing outer loop, regardless of their winding.
            Dictionary<int, int>? depth = null;
            foreach (var other in paths)
            {
                if (other.Id == path.Id) continue;
                var m = Measure(other);
                if (m.MinX > maxX + Epsilon || m.MaxX < minX - Epsilon ||
                    m.MinY > maxY + Epsilon || m.MaxY < minY - Epsilon) continue;
                if (Intersects(other, points, arc, false))
                    return $"{name} chạm {(other.Kind == CamPathKind.Mark ? "nét khắc" : "biên cắt")} của {other.PartLabel}. Hãy dời điểm đầu hoặc chỉnh râu.";
                if (other.Kind == CamPathKind.Mark || !other.IsClosed || !Inside(other, points[^1])) continue;
                depth ??= [];
                depth[other.PartIndex] = depth.GetValueOrDefault(other.PartIndex) + (other.Kind == CamPathKind.Hole ? -1 : 1);
            }
            if (depth != null && depth.Any(kv => kv.Value > (kv.Key == path.PartIndex && path.Kind == CamPathKind.Hole ? 1 : 0)))
                return $"{name} nằm trong phần vật liệu cần giữ. Hãy kiểm tra lại bố trí.";
            return null;
        }
    }

    private static bool Inside(CamPath path, PathPoint point)
    {
        bool inside = false;
        var a = path.Points[^1];
        foreach (var b in path.Points)
        {
            if ((a.Y > point.Y) != (b.Y > point.Y) &&
                point.X < a.X + (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) inside = !inside;
            a = b;
        }
        return inside;
    }

    private static bool Intersects(CamPath path, PathPoint[] lead, ArcSeg? arc, bool own)
    {
        var p = path.Points;
        for (int i = 0; i < p.Count - (path.IsClosed ? 0 : 1); i++)
        {
            var a = p[i];
            var b = p[(i + 1) % p.Count];
            if (arc != null && ArcTouches(arc, lead, a, b, own)) return true;
            for (int j = 1; j < lead.Length; j++)
                if (Touches(lead[j - 1], lead[j], a, b, own && j == 1)) return true;
        }
        return false;
    }

    // For a sweep of at most 180°, a radial unit vector must lie between both end radii.
    private static bool OnSweep(ArcSeg arc, PathPoint[] lead, double x, double y)
    {
        int direction = Math.Sign(arc.SweepRad);
        return direction * ((lead[0].X - arc.Cx) * y - (lead[0].Y - arc.Cy) * x) >= -Epsilon &&
               direction * (x * (lead[^1].Y - arc.Cy) - y * (lead[^1].X - arc.Cx)) >= -Epsilon;
    }

    // Test the specified arc as well as the sampled route. A tangent may not touch any chord.
    private static bool ArcTouches(ArcSeg arc, PathPoint[] lead, PathPoint a, PathPoint b, bool own)
    {
        double length = double.Hypot(b.X - a.X, b.Y - a.Y);
        if (length == 0) return false;
        double ux = (b.X - a.X) / length, uy = (b.Y - a.Y) / length;
        double cx = arc.Cx - a.X, cy = arc.Cy - a.Y;
        double axis = cx * ux + cy * uy;
        double distance = Math.Abs(cx * uy - cy * ux);
        if (distance > arc.R + Epsilon) return false;
        double jx = lead[0].X - a.X, jy = lead[0].Y - a.Y;
        double join = jx * ux + jy * uy;
        // With one root known, reflect it through the center projection. Solving both
        // near a tangent would turn rounding error into a spurious double contact.
        if (own && join >= -Epsilon && join <= length + Epsilon && Math.Abs(jx * uy - jy * ux) <= Epsilon)
            return Hit(2 * axis - join);
        double half = Math.Sqrt(Math.Max(0, arc.R - distance) * (arc.R + distance));
        return Hit(axis - half) || Hit(axis + half);

        bool Hit(double along) =>
            along >= -Epsilon && along <= length + Epsilon &&
            (!own || double.Hypot(along * ux - jx, along * uy - jy) > Epsilon) &&
            OnSweep(arc, lead, (along * ux - cx) / arc.R, (along * uy - cy) / arc.R);
    }

    // Allow only a single contact at a. Overlap along either side of a is still a collision.
    internal static bool Touches(PathPoint a, PathPoint b, PathPoint c, PathPoint d, bool allowStart = false)
    {
        if (Math.Max(a.X, b.X) + Epsilon < Math.Min(c.X, d.X) || Math.Max(c.X, d.X) + Epsilon < Math.Min(a.X, b.X) ||
            Math.Max(a.Y, b.Y) + Epsilon < Math.Min(c.Y, d.Y) || Math.Max(c.Y, d.Y) + Epsilon < Math.Min(a.Y, b.Y))
            return false;
        int sa = Side(c, d, a), sb = Side(c, d, b);
        int sc = Side(a, b, c), sd = Side(a, b, d);
        if (allowStart && sa == 0 && Within(c, d, a))
            return sb == 0 && Within(c, d, b) || sc == 0 && Within(a, b, c) && !Same(a, c) ||
                   sd == 0 && Within(a, b, d) && !Same(a, d);
        return sa * sb < 0 && sc * sd < 0 ||
               sa == 0 && Within(c, d, a) || sb == 0 && Within(c, d, b) ||
               sc == 0 && Within(a, b, c) || sd == 0 && Within(a, b, d);

        static int Side(PathPoint u, PathPoint v, PathPoint p)
        {
            double x = v.X - u.X, y = v.Y - u.Y;
            double cross = x * (p.Y - u.Y) - y * (p.X - u.X);
            return Math.Abs(cross) <= Epsilon * double.Hypot(x, y) ? 0 : Math.Sign(cross);
        }

        static bool Within(PathPoint u, PathPoint v, PathPoint p) =>
            p.X >= Math.Min(u.X, v.X) - Epsilon && p.X <= Math.Max(u.X, v.X) + Epsilon &&
            p.Y >= Math.Min(u.Y, v.Y) - Epsilon && p.Y <= Math.Max(u.Y, v.Y) + Epsilon;

        static bool Same(PathPoint u, PathPoint v) => double.Hypot(u.X - v.X, u.Y - v.Y) <= Epsilon;
    }
}
