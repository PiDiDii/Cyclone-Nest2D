using System.Runtime.CompilerServices;

namespace CycloneNest2D.Core;

/// <summary>Contour thật trong hệ tọa độ cục bộ của chi tiết, dùng khi xếp thủ công.</summary>
public sealed class PlacementOutline
{
    // A move preserves the source shape. A mirror, a rotated shape or a reload
    // produces a different source. Legacy placements also have a 90° flag.
    private static readonly ConditionalWeakTable<DxfShape,
        Dictionary<(bool Rotated, double Width, double Height), PlacementOutline>> Variants = new();

    private PlacementOutline(LoopSet material) => Material = material;

    internal LoopSet Material { get; }
    public bool Reliable => Material.Reliable;
    public double Area => Material.Area;
    public bool ContainsMaterial(double x, double y) => Material.ContainsMaterial(x, y);

    public static PlacementOutline For(Placement placement)
    {
        if (placement.Shape is not { } shape)
            return new PlacementOutline(LoopSet.FromRect(placement.Width, placement.Height));

        var variants = Variants.GetOrCreateValue(shape);
        var key = (placement.Rotated, placement.Width, placement.Height);
        lock (variants)
        {
            if (!variants.TryGetValue(key, out var outline))
            {
                var loops = ShapeOps.Build(shape.Place(0, 0, placement.Rotated), placement.Width, placement.Height);
                variants.Add(key, outline = new PlacementOutline(loops));
            }
            return outline;
        }
    }

    // Keep the mutable LoopSet arrays private to the geometry engine.
    public IReadOnlyList<(double X, double Y)[]> Project(double x, double y)
    {
        var result = new (double X, double Y)[Material.Loops.Count][];
        for (int i = 0; i < result.Length; i++)
        {
            var (xs, ys) = Material.Loops[i];
            var points = new (double X, double Y)[xs.Length];
            for (int k = 0; k < points.Length; k++)
                points[k] = (xs[k] + x, ys[k] + y);
            result[i] = points;
        }
        return result;
    }
}
