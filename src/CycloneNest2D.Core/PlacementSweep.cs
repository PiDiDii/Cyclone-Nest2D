namespace CycloneNest2D.Core;

/// <summary>Checks the entire straight path of a rigid selection on one sheet axis.</summary>
public sealed class PlacementSweep
{
    private readonly Placement[] moving;
    private readonly Placement[] obstacles;
    private readonly double spacing;
    private readonly Dictionary<Placement, LoopSet> contours = new();

    private LoopSet LocalContour(Placement part)
    {
        if (!contours.TryGetValue(part, out var contour))
            contours.Add(part, contour = PlacementOutline.For(part).Material);
        return contour;
    }

    public PlacementSweep(SheetResult sheet, IReadOnlySet<int> selected, double spacing)
    {
        moving = sheet.Placements.Where((_, i) => selected.Contains(i)).ToArray();
        obstacles = sheet.Placements.Where((_, i) => !selected.Contains(i)).ToArray();
        this.spacing = spacing;
    }

    // Up to the first bounding box, no contour can intersect the moving group.
    public double ClearPrefix(int dx, int dy, double limit)
    {
        foreach (var p in moving)
        foreach (var o in obstacles)
        {
            double gap;
            if (dx != 0)
            {
                if (p.Y >= o.Y + o.Height + spacing || o.Y >= p.Y + p.Height + spacing) continue;
                if (dx > 0 && o.X + o.Width + spacing <= p.X || dx < 0 && p.X + p.Width + spacing <= o.X) continue;
                gap = dx > 0 ? o.X - p.X - p.Width : p.X - o.X - o.Width;
            }
            else
            {
                if (p.X >= o.X + o.Width + spacing || o.X >= p.X + p.Width + spacing) continue;
                if (dy > 0 && o.Y + o.Height + spacing <= p.Y || dy < 0 && p.Y + p.Height + spacing <= o.Y) continue;
                gap = dy > 0 ? o.Y - p.Y - p.Height : p.Y - o.Y - o.Height;
            }
            limit = Math.Min(limit, Math.Max(0, gap - spacing));
        }
        return limit;
    }

    public bool IsBlocked(double dx, double dy)
    {
        if (dx != 0 && dy != 0) throw new ArgumentException("Movement must follow one sheet axis.");
        foreach (var part in moving)
        {
            var sweptBox = new Rect(part.X + Math.Min(0, dx), part.Y + Math.Min(0, dy),
                                    part.Width + Math.Abs(dx), part.Height + Math.Abs(dy));
            foreach (var obstacle in obstacles)
            {
                var box = new Rect(obstacle.X - spacing, obstacle.Y - spacing,
                                   obstacle.Width + 2 * spacing, obstacle.Height + 2 * spacing);
                if (sweptBox.Right <= box.X || box.Right <= sweptBox.X ||
                    sweptBox.Top <= box.Y || box.Top <= sweptBox.Y) continue;
                if (part.Shape == null && obstacle.Shape == null) return true;

                var a = LocalContour(part);
                var b = LocalContour(obstacle);
                if (!a.Reliable || !b.Reliable) return true;
                double gap = Math.Max(0, spacing - RasterNester.GapTol);
                if (ShapeOps.Conflict(a, part.X, part.Y, b, obstacle.X, obstacle.Y, gap) ||
                    ShapeOps.Conflict(a, part.X + dx, part.Y + dy, b, obstacle.X, obstacle.Y, gap)) return true;

                // Every newly covered point is crossed by a boundary. A translated
                // edge sweeps a parallelogram, including edges on the inside of holes.
                foreach (var loop in a.LoopSegments)
                {
                    foreach (var edge in loop)
                    {
                        if (edge.Vx * dy == edge.Vy * dx) continue;
                        if (part.X + edge.MaxX + Math.Max(0, dx) < box.X || part.X + edge.MinX + Math.Min(0, dx) > box.Right ||
                            part.Y + edge.MaxY + Math.Max(0, dy) < box.Y || part.Y + edge.MinY + Math.Min(0, dy) > box.Top) continue;
                        var strip = new LoopSet();
                        strip.Loops.Add((new[] { edge.X1, edge.X2, edge.X2 + dx, edge.X1 + dx },
                                         new[] { edge.Y1, edge.Y2, edge.Y2 + dy, edge.Y1 + dy }));
                        strip.Finish();
                        if (ShapeOps.Conflict(strip, part.X, part.Y, b, obstacle.X, obstacle.Y, gap)) return true;
                    }
                }
            }
        }
        return false;
    }
}
