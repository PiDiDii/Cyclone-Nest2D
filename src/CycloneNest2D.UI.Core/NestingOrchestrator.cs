using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

/// <summary>
/// Coordinates the preflight checks and material grouping used before a nest run.
/// </summary>
public sealed class NestingOrchestrator
{
    public IReadOnlyList<SheetPreset> GetManualSheetPresets(IEnumerable<PartItem> parts, NestSettings settings)
    {
        var pending = parts.Where(part => part.IsValid && part.RemainingQuantity > 0 &&
            part.Thickness > 0 && !string.IsNullOrWhiteSpace(part.Material) &&
            !string.Equals(part.Material, "Chưa phân loại", StringComparison.OrdinalIgnoreCase))
            .ToLookup(part => (MaterialKey(part.Material), Math.Round(part.Thickness, 4)));
        return settings.SheetPresets
            .Where(preset => double.IsFinite(preset.Width) && double.IsFinite(preset.Height) &&
                pending[(MaterialKey(preset.Material), Math.Round(preset.Thickness, 4))]
                    .Any(part => PartManagementService.FitsStock(part, preset, settings.Margin, part.CanRotate)))
            .OrderBy(preset => preset.Material, StringComparer.OrdinalIgnoreCase)
            .ThenBy(preset => preset.Thickness)
            .ThenBy(preset => preset.Width * preset.Height)
            .ToArray();
    }

    public IReadOnlyList<IGrouping<(string Material, double Thickness), PartItem>> GroupMaterialThicknesses(IEnumerable<PartItem> parts)
    {
        return parts.Where(p => p.Quantity > 0 && p.IsValid)
            .GroupBy(p => (Material: MaterialKey(p.Material), Thickness: Math.Round(p.Thickness, 4)))
            .OrderBy(g => g.Key.Material, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Key.Thickness)
            .ToList();
    }

    public List<string> BuildPreflightIssues(IEnumerable<PartItem> parts, NestSettings settings, IEnumerable<SheetPreset>? validSheets = null)
    {
        var preflight = new List<string>();
        var active = parts.Where(p => p.Quantity > 0).ToList();
        var usable = active.Where(p => p.IsValid).ToList();
        foreach (var part in active.Where(p => p.HasDxfError))
            preflight.Add($"{part.Name}: {part.Error} Sửa bản vẽ hoặc chọn lại layer trước khi nesting.");
        var sheets = (validSheets ?? settings.SheetPresets.Where(s => !string.IsNullOrWhiteSpace(s.Material) &&
                !string.Equals(s.Material, "Chưa phân loại", StringComparison.OrdinalIgnoreCase) && s.Thickness > 0 &&
                s.Width > 2 * settings.Margin && s.Height > 2 * settings.Margin)).ToList();

        foreach (var p in usable)
        {
            if (string.IsNullOrWhiteSpace(p.Material))
                preflight.Add($"{p.Name}: hãy chọn vật liệu/độ dày từ Danh sách khổ tấm.");
            if (!(p.Thickness > 0))
                preflight.Add($"{p.Name}: cấu hình đã chọn chưa có độ dày hợp lệ.");
        }

        foreach (var group in GroupMaterialThicknesses(usable))
        {
            if (string.IsNullOrWhiteSpace(group.First().Material) || group.Key.Thickness <= 0) continue;
            bool hasSheet = sheets.Any(sh => MaterialKey(sh.Material) == group.Key.Material && Math.Round(sh.Thickness, 4) == group.Key.Thickness);
            if (!hasSheet)
                preflight.Add($"{group.First().Material} · {group.Key.Thickness:0.####} mm: chưa có khổ tấm khả dụng tương ứng trong Danh sách khổ tấm.");
        }

        return preflight;
    }

    internal static bool PreferSheet(SheetResult candidate, SheetResult? current,
        IReadOnlyDictionary<string, int>? priorities)
    {
        if (current == null) return true;
        if (priorities != null)
        {
            int comparison = NestingPriority.Compare(candidate.Placements.Select(p => priorities[p.PartName]),
                current.Placements.Select(p => priorities[p.PartName]));
            if (comparison != 0) return comparison > 0;
        }

        if (candidate.Placements.Count != current.Placements.Count)
            return candidate.Placements.Count > current.Placements.Count;
        double utilization = candidate.Utilization - current.Utilization;
        if (Math.Abs(utilization) > 1e-9) return utilization > 0;
        return candidate.Width * candidate.Height < current.Width * current.Height;
    }

    public static string MaterialKey(string? material) => (material ?? string.Empty).Trim().ToUpperInvariant();
}
