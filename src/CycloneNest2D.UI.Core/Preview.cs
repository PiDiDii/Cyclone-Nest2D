using System.Runtime.CompilerServices;
using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

/// <summary>Một chi tiết đã đặt, ở dạng vẽ được: toạ độ mm trên tấm, gốc dưới-trái (view phải lật trục Y).</summary>
public sealed class PreviewPart
{
    public int Index { get; init; }
    public string Name { get; init; } = "";
    public string Label { get; init; } = "";
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public int ColorIndex { get; init; }
    public bool IsRotated { get; init; }
    public string? InvalidReason { get; init; }
    /// <summary>Đa giác kín: tô theo quy tắc even-odd (lỗ tự trống).</summary>
    public IReadOnlyList<(double X, double Y)[]> Loops { get; init; } = Array.Empty<(double, double)[]>();
    /// <summary>Đường khắc dấu đã chuyển sang tọa độ của tấm, chỉ dùng để hiển thị.</summary>
    public IReadOnlyList<Seg> Marks { get; init; } = Array.Empty<Seg>();
    /// <summary>Có dùng hình thật không (false = chỉ hộp bao chữ nhật).</summary>
    public bool HasShape { get; init; }

    internal PlacementOutline? MaterialTest { get; init; }

    /// <summary>Điểm (mm trên tấm) nằm trên vật liệu của chi tiết (lỗ không tính).</summary>
    public bool HitsMaterial(double x, double y)
    {
        if (x < X || x > X + Width || y < Y || y > Y + Height) return false;
        return MaterialTest == null || MaterialTest.ContainsMaterial(x - X, y - Y);
    }
}

public sealed class PreviewScene
{
    public double SheetWidth { get; init; }
    public double SheetHeight { get; init; }
    public double Margin { get; init; }
    public double Spacing { get; init; }
    public IReadOnlyList<PreviewPart> Parts { get; init; } = Array.Empty<PreviewPart>();
    public string Title { get; init; } = "";
    public bool HasMarks => Parts.Any(part => part.Marks.Count > 0);

    /// <summary>Chi tiết ở trên cùng tại điểm (mm), hoặc -1.</summary>
    public int HitTest(double x, double y)
    {
        for (int i = Parts.Count - 1; i >= 0; i--)
            if (Parts[i].HitsMaterial(x, y)) return Parts[i].Index;
        return -1;
    }

    public static readonly string[] Palette =
    {
        "#4E79A7", "#F28E2B", "#59A14F", "#B07AA1", "#76B7B2", "#EDC948",
        "#FF9DA7", "#9C755F", "#8CD17D", "#86BCB6", "#D37295", "#A0CBE8",
    };

    public static int ColorIndexForName(string name)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char ch in name.ToUpperInvariant()) { hash ^= ch; hash *= 16777619; }
            return (int)(hash % (uint)Palette.Length);
        }
    }

    public static PreviewScene Empty(SheetDefinition def) => new()
    {
        SheetWidth = def.Width,
        SheetHeight = def.Height,
        Margin = def.Margin,
        Spacing = def.Spacing,
    };
}

public static class PreviewBuilder
{
    // Edits replace placement records. Reuse unchanged projections between the
    // sheet and its thumbnail without retaining old drawings in the undo stack.
    private static readonly ConditionalWeakTable<Placement, WeakReference<PreviewPart>> Projections = new();

    public static PreviewScene Build(SheetResult sheet, SheetDefinition def,
        IReadOnlyDictionary<int, string>? invalidPlacements = null)
    {
        var parts = new List<PreviewPart>(sheet.Placements.Count);

        for (int i = 0; i < sheet.Placements.Count; i++)
        {
            var p = sheet.Placements[i];
            string? reason = invalidPlacements?.GetValueOrDefault(i);
            if (Projections.TryGetValue(p, out var projection) &&
                projection.TryGetTarget(out var cached) && cached.Index == i && cached.InvalidReason == reason)
            {
                parts.Add(cached);
                continue;
            }
            var outline = PlacementOutline.For(p);
            bool shaped = p.Shape != null && outline.Reliable && outline.Area > 0;
            if (!shaped && p.Shape != null)
                outline = PlacementOutline.For(p with { Shape = null });
            var part = new PreviewPart
            {
                Index = i,
                Name = p.PartName,
                Label = $"{p.PartName} #{p.Instance}",
                X = p.X,
                Y = p.Y,
                Width = p.Width,
                Height = p.Height,
                ColorIndex = PreviewScene.ColorIndexForName(p.PartName),
                IsRotated = p.IsRotated,
                InvalidReason = reason,
                Loops = outline.Project(p.X, p.Y),
                Marks = p.Shape is { MarkSegments.Count: > 0 } shape
                    ? shape.PlaceMarks(p.X, p.Y, p.Rotated).ToArray()
                    : Array.Empty<Seg>(),
                HasShape = shaped,
                MaterialTest = outline,
            };
            Projections.AddOrUpdate(p, new WeakReference<PreviewPart>(part));
            parts.Add(part);
        }

        return new PreviewScene
        {
            SheetWidth = def.Width,
            SheetHeight = def.Height,
            Margin = def.Margin,
            Spacing = def.Spacing,
            Parts = parts,
            Title = $"Tấm {sheet.Index}: {sheet.Placements.Count} chi tiết, hiệu suất {sheet.Utilization:P1}",
        };
    }
}
