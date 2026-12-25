namespace CycloneNest2D.UI;

public sealed partial class MainViewModel
{
    private NestingPatternItem[] OrderPatterns()
    {
        if (IsStale || !IsIdle) throw new InvalidOperationException("Hãy cập nhật Nesting trước khi sắp thứ tự.");
        var patterns = SheetGroups.SelectMany(g => g.Patterns).ToArray();
        if (patterns.Length == 0) throw new InvalidOperationException("Chưa có mẫu xếp.");
        if (patterns.Any(p => p.Sheets.Any(s => _manualPlacementErrors.TryGetValue(s.Sheet, out var errors) && errors.Count > 0)))
            throw new InvalidOperationException("Có mẫu chứa vị trí chi tiết không hợp lệ. Hãy sửa trong Nesting.");
        return patterns;
    }

    public CamOrderBatch PrepareCamOrderBatch() => Cam.PrepareOrderBatch(OrderPatterns(), DefinitionFor);

    public bool ApplyCamOrderBatch(CamOrderBatch batch, out string? error)
    {
        try
        {
            var keys = OrderPatterns().Select(p => NestingPatternGrouping.CamLayoutKey(p.Sheet, DefinitionFor(p.Sheet)))
                .ToHashSet(StringComparer.Ordinal);
            if (!keys.SetEquals(batch.Entries.Select(e => e.Key)))
            {
                error = "Danh sách mẫu đã thay đổi. Hãy xem trước lại.";
                return false;
            }
            return Cam.ApplyOrderBatch(batch, out error);
        }
        catch (InvalidOperationException ex) { error = ex.Message; return false; }
    }

    public bool UndoCamOrderBatch(out string? error)
    {
        try
        {
            var keys = OrderPatterns().Select(p => NestingPatternGrouping.CamLayoutKey(p.Sheet, DefinitionFor(p.Sheet)))
                .ToHashSet(StringComparer.Ordinal);
            return Cam.UndoOrderBatch(keys, out error);
        }
        catch (InvalidOperationException ex) { error = ex.Message; return false; }
    }
}
