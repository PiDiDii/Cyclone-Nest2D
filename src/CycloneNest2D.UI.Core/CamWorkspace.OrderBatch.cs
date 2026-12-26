using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed class CamOrderBatch
{
    internal sealed record Entry(string Key, string Name, CamEditor Editor, CamOptimizationRequest Request, CamPlan? Previous);
    internal sealed record Item(Entry Entry, CamOptimizationResult Result);
    internal long Generation { get; }
    internal CamEditor? Active { get; }
    internal IReadOnlyList<Entry> Entries { get; }
    internal IReadOnlyList<Item> Items { get; private set; } = [];
    public string? Error { get; private set; }
    public CamOptimizationResult? ActiveResult =>
        Items.FirstOrDefault(item => ReferenceEquals(item.Entry.Editor, Active))?.Result;
    public int ChangedCount => Items.Count(i => i.Result.Changed);
    public double BeforeTravel => Items.Sum(i => i.Result.Before.Travel);
    public double AfterTravel => Items.Sum(i => i.Result.After.Travel);

    internal CamOrderBatch(long generation, CamEditor? active, IReadOnlyList<Entry> entries) =>
        (Generation, Active, Entries) = (generation, active, entries);

    public void Preview(CamOrderOptions options, CancellationToken token = default)
    {
        var items = new List<Item>();
        Error = null;
        Items = [];
        foreach (var entry in Entries)
        {
            token.ThrowIfCancellationRequested();
            var proposal = CamOrderPlanner.Plan(entry.Request, options, token);
            if (proposal.Result == null)
            {
                Error = $"{entry.Name} · {proposal.Error}";
                return;
            }
            items.Add(new(entry, proposal.Result));
        }
        Items = items;
    }
}

public sealed partial class CamWorkspace
{
    private long _generation;
    private sealed record OrderUndo(long Generation, IReadOnlyList<CamOrderBatch.Item> Items);
    private OrderUndo? _orderUndo;
    public bool CanUndoOrderBatch => _orderUndo?.Generation == _generation;

    internal CamOrderBatch PrepareOrderBatch(IEnumerable<NestingPatternItem> patterns,
        Func<SheetResult, SheetDefinition> definitionFor)
    {
        Remember();
        var entries = new List<CamOrderBatch.Entry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pattern in patterns)
        {
            var sheet = pattern.Sheet;
            string key = NestingPatternGrouping.CamLayoutKey(sheet, definitionFor(sheet));
            if (!seen.Add(key)) continue;
            var previous = _plans.GetValueOrDefault(key);
            var editor = Editor?.LayoutKey == key ? Editor :
                new CamEditor(key, sheet.Width, sheet.Height, CamGeometry.Build(sheet), previous);
            if (editor.PlanRejected)
                throw new InvalidDataException($"{pattern.Name} · Kế hoạch đã lưu không hợp lệ.");
            entries.Add(new(key, pattern.Name, editor, editor.PrepareOptimization(), previous));
        }
        return new(_generation, Editor, entries);
    }

    internal bool ApplyOrderBatch(CamOrderBatch batch, out string? error)
    {
        error = null;
        if (batch.Generation != _generation || !ReferenceEquals(batch.Active, Editor))
        {
            error = "Kế hoạch đã thay đổi. Hãy xem trước lại.";
            return false;
        }
        if (batch.Error != null || batch.Items.Count != batch.Entries.Count)
        {
            error = batch.Error ?? "Chưa xem trước đầy đủ.";
            return false;
        }
        var changed = batch.Items.Where(i => i.Result.Changed).ToArray();
        if (changed.Length == 0) return true;
        // Validate detached editors first. No stored plan changes until every result is valid.
        foreach (var item in changed.Where(i => !ReferenceEquals(i.Entry.Editor, Editor)))
            if (!item.Entry.Editor.ApplyOptimization(item.Result))
            {
                error = $"{item.Entry.Name} · {item.Entry.Editor.Error}";
                return false;
            }
        var active = changed.FirstOrDefault(i => ReferenceEquals(i.Entry.Editor, Editor));
        if (active != null && !active.Entry.Editor.ApplyOptimization(active.Result))
        {
            error = active.Entry.Editor.Error;
            return false;
        }
        foreach (var item in changed)
        {
            var plan = item.Entry.Editor.Snapshot();
            if (plan == null) _plans.Remove(item.Entry.Key);
            else _plans[item.Entry.Key] = plan;
        }
        _generation++;
        _orderUndo = new(_generation, changed);
        Changed?.Invoke();
        return true;
    }

    internal bool UndoOrderBatch(IReadOnlySet<string> currentKeys, out string? error)
    {
        error = null;
        if (_orderUndo is not { } undo || undo.Generation != _generation)
        {
            error = "Không còn đợt sắp xếp có thể hoàn tác.";
            return false;
        }
        if (undo.Items.Any(i => !currentKeys.Contains(i.Entry.Key)))
        {
            error = "Bố trí đã thay đổi. Không thể hoàn tác đợt sắp xếp này.";
            return false;
        }
        var active = undo.Items.FirstOrDefault(i => i.Entry.Key == Editor?.LayoutKey);
        if (active != null && Editor is { } editor)
        {
            var lookup = editor.Paths.ToDictionary(p => p.Id, StringComparer.Ordinal);
            var oldOrder = active.Entry.Request.Paths.Select(p => lookup[p.Id]).ToArray();
            var restore = active.Result with { Revision = editor.Revision, Paths = oldOrder,
                Edits = editor.Edits, Changed = true };
            if (!editor.ApplyOptimization(restore)) { error = editor.Error; return false; }
        }
        foreach (var item in undo.Items)
        {
            if (item.Entry.Previous == null) _plans.Remove(item.Entry.Key);
            else _plans[item.Entry.Key] = item.Entry.Previous;
        }
        _generation++;
        _orderUndo = null;
        Changed?.Invoke();
        return true;
    }
}
