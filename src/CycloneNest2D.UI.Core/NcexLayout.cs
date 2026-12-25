using CycloneNest2D.Core;
using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

/// <summary>Bind part definitions, CAD entities and consecutive laser-on strokes to the same CAM route.</summary>
internal static class NcexLayout
{
    public static NcexDrawing Build(NestingPatternItem pattern, CamEditor editor)
    {
        var sheet = pattern.Sheet;
        var definitions = new List<NcexPart>();
        int nextId = 1000;
        // Distinguish transformed definitions even when their bounding boxes match.
        // Reserve a pair of consecutive IDs for each entity in Draft and Result.
        int Allocate() { nextId += 2; return nextId; }
        var indexed = editor.Paths.ToLookup(p => p.PartIndex);
        var partIds = new int[sheet.Placements.Count];
        foreach (var same in sheet.Placements.Select((p, i) => (p, i)).GroupBy(x =>
                     (x.p.PartName, x.p.Width, x.p.Height, x.p.Rotated, x.p.AngleDeg,
                      Shape: NestingPatternGrouping.CamShapeKeyFor(x.p.Shape))))
        {
            int partId = Allocate();
            foreach (var item in same) partIds[item.i] = partId;
            var (part, index) = same.First();
            var shapes = new List<NcexFigure>();
            foreach (var path in indexed[index])
            {
                PathPoint Local(PathPoint pt) => (pt.X - part.X, pt.Y - part.Y);
                var points = path.Points.Select(Local).ToList();
                if (path.IsClosed) points.Add(points[0]);
                var circle = path.SourceCircle;
                if (circle != null) circle = circle with { Cx = circle.Cx - part.X, Cy = circle.Cy - part.Y };
                shapes.Add(new(Allocate(), Layer(path), path.Kind == CamPathKind.Outer, points, circle));
            }
            // Older workspaces can omit Placement.Area for parts with holes.
            var area = part.Area > 0 ? part.Area : PlacementOutline.For(part).Area;
            definitions.Add(new(partId, part.PartName, area, same.Count(), shapes));
        }

        // Keep distinct part instances in each connected component. BindPartID may
        // repeat a definition when several copies of the same part share a cut.
        var parents = Enumerable.Range(0, partIds.Length).ToArray();
        int Find(int n)
        {
            while (n != parents[n]) n = parents[n] = parents[parents[n]];
            return n;
        }
        var byId = editor.Paths.ToDictionary(p => p.Id);
        var shared = new HashSet<string>();
        foreach (var edge in editor.EnabledEdges)
        {
            int a = Find(byId[edge.FirstId].PartIndex), b = Find(byId[edge.SecondId].PartIndex);
            parents[b] = a;
            shared.Add(edge.FirstId);
            shared.Add(edge.SecondId);
        }
        var members = Enumerable.Range(0, partIds.Length).ToLookup(Find, n => partIds[n]);
        var grouped = new Dictionary<int, List<NcexFigure>>();
        var strokes = new List<NcexStroke>();
        var moves = editor.Simulation.Moves;
        for (int i = 0; i < moves.Count;)
        {
            if (moves[i].Kind == CamMotion.Travel) { i++; continue; }
            var path = byId[moves[i].PathId];
            int component = Find(path.PartIndex);
            if (!grouped.TryGetValue(component, out var shapes)) grouped.Add(component, shapes = []);
            int first = i++;
            while (i < moves.Count && moves[i].Kind != CamMotion.Travel && moves[i].PathId == path.Id) i++;
            var chunk = new CamMove[i - first];
            for (int j = first; j < i; j++) chunk[j - first] = moves[j];
            string owners = path.Kind == CamPathKind.Outer ? string.Join(",", members[component]) : "";
            shapes.Add(Convert(Allocate(), path, editor.Edits[path.Id], shared.Contains(path.Id), chunk, owners, strokes));
        }
        var groups = grouped.Select(pair => new NcexGroup(Allocate(), members[pair.Key].ToArray(), pair.Value)).ToArray();
        if (strokes.Count == 0 || groups.Length != members.Count)
            throw new InvalidDataException("Có chi tiết thiếu đường gia công. Hãy kiểm tra lại mẫu.");
        strokes[^1] = strokes[^1] with { Last = true };
        var utilization = definitions.Sum(p => p.Area * p.Count) / (sheet.Width * sheet.Height);
        return new(pattern.Name, sheet.Width, sheet.Height, sheet.Thickness, pattern.Quantity, utilization,
            definitions, groups, strokes);
    }

    private static int Layer(CamPath path) => path.Kind == CamPathKind.Mark ? 1 : 0;

    private static NcexLead? Lead(CamLead? lead)
    {
        if (lead == null) return null;
        bool arc = lead.Kind == CamLeadKind.Arc;
        double angle = lead.Angle * Math.PI / 180;
        return new(arc, arc ? lead.Radius * angle : lead.Length, angle, arc ? lead.Radius : 0);
    }

    // A Travel starts a new CAD entity (e.g. the second side of a shared edge).
    // A Joint starts another CNC stroke but retains the same continuous CAD entity.
    private static NcexFigure Convert(int id, CamPath path, CamPathEdit edit, bool shared,
        CamMove[] moves, string owners, List<NcexStroke> strokes)
    {
        int layer = Layer(path);
        var enter = moves[0].Kind == CamMotion.LeadIn ? edit.LeadIn : null;
        var exit = moves[^1].Kind == CamMotion.LeadOut ? edit.LeadOut : null;
        if (path.SourceCircle is { } c && !shared && edit.Joints is not { Count: > 0 } &&
            enter == null && exit == null)
        {
            var requested = CamGeometry.PointAt(path, edit.Start);
            double dx = requested.X - c.Cx, dy = requested.Y - c.Cy;
            double length = double.Hypot(dx, dy);
            if (length <= 1e-7) throw new InvalidDataException("Điểm đầu đường tròn không hợp lệ.");
            PathPoint center = (c.Cx, c.Cy);
            PathPoint begin = (c.Cx + c.R * dx / length, c.Cy + c.R * dy / length);
            PathPoint opposite = (c.Cx - c.R * dx / length, c.Cy - c.R * dy / length);
            strokes.Add(new(id, id + 1, layer, owners, begin, [
                new(opposite, Center: center, Clockwise: edit.Reversed),
                new(begin, Center: center, Clockwise: edit.Reversed)]));
            return new(id, layer, path.Kind == CamPathKind.Outer, [], c, edit.Reversed);
        }

        var points = new List<PathPoint>();
        var gaps = new List<NcexGap>();
        var active = new List<NcexMove>();
        PathPoint start = moves[0].From;
        void CloseStroke()
        {
            if (active.Count == 0) return;
            strokes.Add(new(id, id + 1, layer, owners, start, active.ToArray()));
            active.Clear();
        }

        for (int i = 0; i < moves.Length; i++)
        {
            var move = moves[i];
            if (move.Kind is CamMotion.LeadIn or CamMotion.LeadOut)
            {
                bool incoming = move.Kind == CamMotion.LeadIn;
                var kind = incoming ? NcexMoveKind.LeadIn : NcexMoveKind.LeadOut;
                if (CamTechnology.LeadArc(path, edit, incoming) is { } arc)
                {
                    while (i + 1 < moves.Length && moves[i + 1].Kind == move.Kind) i++;
                    active.Add(new(moves[i].To, kind, (arc.Cx, arc.Cy), incoming ? arc.SweepRad > 0 : arc.SweepRad < 0));
                }
                else active.Add(new(move.To, kind));
                continue;
            }
            if (points.Count == 0) points.Add(move.From);
            if (move.Kind == CamMotion.Joint)
            {
                CloseStroke();
                int segment = points.Count - 1;
                double length = 0;
                do
                {
                    length += moves[i].Length;
                    points.Add(moves[i].To);
                    i++;
                } while (i < moves.Length && moves[i].Kind == CamMotion.Joint);
                start = moves[--i].To;
                gaps.Add(new(segment, 0, length));
                continue;
            }
            points.Add(move.To);
            active.Add(new(move.To));
        }
        CloseStroke();
        if (points.Count < 2 || moves[0].Kind == CamMotion.Joint || moves[^1].Kind == CamMotion.Joint)
            throw new InvalidDataException($"{path.PartLabel} · Khoảng giữ phôi nằm ở đầu hoặc cuối đoạn cắt.");
        bool closed = path.IsClosed && double.Hypot(points[0].X - points[^1].X, points[0].Y - points[^1].Y) < 1e-7;
        if (closed) points[^1] = points[0];
        return new(id, layer, path.Kind == CamPathKind.Outer && closed, points,
            Shared: shared, Gaps: gaps, Entry: Lead(enter), Exit: Lead(exit));
    }
}
