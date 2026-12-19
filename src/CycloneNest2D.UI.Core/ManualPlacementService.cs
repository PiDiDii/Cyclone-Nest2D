using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

/// <summary>
/// Encapsulates the validation and movement rules for manual placement adjustment.
/// </summary>
public sealed class ManualPlacementService
{
    public string? CheckMove(SheetResult sheet, SheetDefinition definition, int index, double x, double y)
    {
        if (sheet == null || definition == null) return "Không có tấm để đặt.";
        if (index < 0 || index >= sheet.Placements.Count)
            return "Không có chi tiết được chọn.";

        var candidate = PlacementOps.Moved(sheet.Placements[index], x, y);
        return Validator.CheckPlacement(sheet, index, candidate, definition);
    }

    public string? CheckMoveSelected(SheetResult sheet, SheetDefinition definition, IEnumerable<int> selectedIndices, double dx, double dy)
    {
        var selected = selectedIndices.Where(i => i >= 0 && i < sheet.Placements.Count).ToHashSet();
        return CheckSelection(sheet, definition, selected, dx, dy);
    }

    private static string? CheckSelection(SheetResult sheet, SheetDefinition definition, HashSet<int> selected, double dx, double dy)
    {
        if (selected.Count == 0) return "Chưa chọn chi tiết.";
        if (selected.Count == 1)
        {
            int index = selected.First();
            var part = sheet.Placements[index];
            return Validator.CheckPlacement(sheet, index, PlacementOps.Moved(part, part.X + dx, part.Y + dy), definition);
        }

        var obstacles = new SheetResult
        {
            Index = sheet.Index,
            Width = sheet.Width,
            Height = sheet.Height,
            Material = sheet.Material,
            Thickness = sheet.Thickness,
            StockName = sheet.StockName
        };

        for (int i = 0; i < sheet.Placements.Count; i++)
        {
            if (!selected.Contains(i)) obstacles.Placements.Add(sheet.Placements[i]);
        }

        foreach (int index in selected.Order())
        {
            var candidate = PlacementOps.Moved(sheet.Placements[index], sheet.Placements[index].X + dx, sheet.Placements[index].Y + dy);
            string? error = Validator.CheckPlacement(obstacles, -1, candidate, definition);
            if (error != null) return error;
            obstacles.Placements.Add(candidate);
        }

        return null;
    }

    public bool TryMoveSelected(SheetResult sheet, SheetDefinition definition, IEnumerable<int> selectedIndices, double dx, double dy)
        => TryMoveSelected(sheet, definition, selectedIndices, dx, dy, out _);

    public bool TryMoveSelected(SheetResult sheet, SheetDefinition definition, IEnumerable<int> selectedIndices, double dx, double dy, out string? error)
    {
        var selected = selectedIndices.Where(i => i >= 0 && i < sheet.Placements.Count).ToHashSet();
        error = CheckSelection(sheet, definition, selected, dx, dy);
        if (error != null) return false;
        if ((dx == 0 || dy == 0) && new PlacementSweep(sheet, selected, definition.Spacing).IsBlocked(dx, dy))
        {
            error = "Có vật cản trên đường di chuyển.";
            return false;
        }
        ApplyMove(sheet, selected, dx, dy);
        return true;
    }

    private static void ApplyMove(SheetResult sheet, IEnumerable<int> selected, double dx, double dy)
    {
        foreach (int index in selected)
        {
            var placement = sheet.Placements[index];
            sheet.Placements[index] = PlacementOps.Moved(placement, placement.X + dx, placement.Y + dy);
        }
    }

    public bool MoveSelectedUntilBlocked(SheetResult sheet, SheetDefinition definition, IEnumerable<int> selectedIndices, double dx, double dy)
    {
        var selected = selectedIndices.Where(i => i >= 0 && i < sheet.Placements.Count).ToHashSet();
        if (selected.Count == 0 || (dx == 0) == (dy == 0)) return false;
        int sx = Math.Sign(dx), sy = Math.Sign(dy);
        double limit = selected.Min(i =>
        {
            var p = sheet.Placements[i];
            if (sx > 0) return sheet.Width - definition.Margin - p.X - p.Width;
            if (sx < 0) return p.X - definition.Margin;
            if (sy > 0) return sheet.Height - definition.Margin - p.Y - p.Height;
            return p.Y - definition.Margin;
        });
        const double resolution = 0.000001;
        if (limit <= resolution) return false;

        var sweep = new PlacementSweep(sheet, selected, definition.Spacing);
        double distance = limit;
        double clear = sweep.ClearPrefix(sx, sy, limit);
        if (clear < limit && sweep.IsBlocked(sx * limit, sy * limit))
        {
            // A blocked prefix remains blocked for every longer translation.
            double low = clear, high = limit;
            if (sweep.IsBlocked(sx * (low + resolution), sy * (low + resolution))) high = low;
            while (high - low > resolution)
            {
                double mid = low + (high - low) / 2;
                if (mid == low || mid == high) break;
                if (sweep.IsBlocked(sx * mid, sy * mid)) high = mid;
                else low = mid;
            }
            distance = low;
        }

        double moveX = sx * distance, moveY = sy * distance;
        if (distance <= resolution || CheckSelection(sheet, definition, selected, moveX, moveY) != null)
            return false;
        ApplyMove(sheet, selected, moveX, moveY);
        return true;
    }

    public string? TryMove(SheetResult sheet, SheetDefinition definition, int index, double x, double y)
    {
        string? error = CheckMove(sheet, definition, index, x, y);
        if (error != null) return error;

        sheet.Placements[index] = PlacementOps.Moved(sheet.Placements[index], x, y);
        return null;
    }

    public bool MoveUntilBlocked(SheetResult sheet, SheetDefinition definition, int index, double dx, double dy)
        => MoveSelectedUntilBlocked(sheet, definition, new[] { index }, dx, dy);

    public bool TryMirror(SheetResult sheet, SheetDefinition definition, int index)
    {
        if (index < 0 || index >= sheet.Placements.Count) return false;
        var before = sheet.Placements[index];
        var candidate = before with { Shape = before.Shape == null ? null : ShapeOps.MirrorHorizontal(before.Shape) };
        if (Validator.CheckPlacement(sheet, index, candidate, definition) != null) return false;
        sheet.Placements[index] = candidate;
        return true;
    }

    public bool TryRotate(SheetResult sheet, SheetDefinition definition, int index)
    {
        if (index < 0 || index >= sheet.Placements.Count) return false;
        var candidate = PlacementOps.Rotated90(sheet.Placements[index]);
        if (Validator.CheckPlacement(sheet, index, candidate, definition) != null) return false;
        sheet.Placements[index] = candidate;
        return true;
    }
}
