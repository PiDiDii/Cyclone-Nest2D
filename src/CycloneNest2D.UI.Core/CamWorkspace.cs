using System.ComponentModel;
using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

/// <summary>One active drawing. Keep only edits for other layouts, including layouts still in Nesting undo.</summary>
public sealed partial class CamWorkspace
{
    private readonly Dictionary<string, CamPlan> _plans = new(StringComparer.Ordinal);
    private SheetResult? _sheet;
    public CamEditor? Editor { get; private set; }
    public string Message { get; private set; } = "";
    internal event Action? Changed;

    internal void Reset(IEnumerable<CamPlan>? plans = null)
    {
        _generation++;
        _orderUndo = null;
        Detach();
        _plans.Clear();
        if (plans != null)
            foreach (var plan in plans) _plans.Add(plan.LayoutKey, plan);
        Message = "";
    }

    private void Detach()
    {
        if (Editor != null) Editor.PropertyChanged -= OnEdit;
        Editor = null;
        _sheet = null;
    }

    private void OnEdit(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(CamEditor.Revision)) return;
        _generation++;
        _orderUndo = null;
        Changed?.Invoke();
    }

    private void Remember()
    {
        if (Editor is not { Revision: > 0 } editor) return;
        if (editor.Snapshot() is { } plan) _plans[editor.LayoutKey] = plan;
        else _plans.Remove(editor.LayoutKey);
    }

    internal IReadOnlyList<CamPlan> ForSave(IEnumerable<NestingPatternItem> patterns,
        Func<SheetResult, SheetDefinition> definitionFor)
    {
        Remember();
        if (_plans.Count == 0) return [];
        var active = patterns.Select(p => NestingPatternGrouping.CamLayoutKey(p.Sheet, definitionFor(p.Sheet)))
            .ToHashSet(StringComparer.Ordinal);
        return _plans.Values.Where(p => active.Contains(p.LayoutKey)).ToArray();
    }

    internal CamEditor? Open(NestingPatternItem? pattern, Func<SheetResult, SheetDefinition> definitionFor,
        string? problem)
    {
        var sheet = pattern?.Sheet;
        if (sheet == null || sheet.Placements.Count == 0 || problem != null)
        {
            Remember();
            Detach();
            Message = problem ?? (sheet == null
                ? "Xếp chi tiết trong tab Nesting rồi quay lại để chỉnh đường cắt."
                : "Tấm đang chọn chưa có chi tiết. Chọn mẫu khác hoặc đặt chi tiết trong Nesting.");
            return null;
        }
        var key = NestingPatternGrouping.CamLayoutKey(sheet, definitionFor(sheet));
        if (ReferenceEquals(_sheet, sheet) && Editor?.LayoutKey == key) return Editor;

        Remember();
        bool changed = ReferenceEquals(_sheet, sheet) && Editor?.LayoutKey != key;
        Detach();
        try
        {
            var paths = CamGeometry.Build(sheet);
            var saved = _plans.GetValueOrDefault(key);
            var editor = new CamEditor(key, sheet.Width, sheet.Height, paths, saved)
                { Material = sheet.Material, Thickness = sheet.Thickness };
            var warnings = new List<string>();
            if (editor.PlanRejected)
            {
                _plans.Remove(key);
                warnings.Add("Kế hoạch đã lưu không khớp hoặc có xung đột. Đã mở đường mặc định. Hãy kiểm tra lại trước khi lưu.");
            }
            else if (saved == null && (changed || sheet.IsModified))
                warnings.Add("Bố trí đã thay đổi. Hãy kiểm tra lại các đường mặc định trên mẫu này.");
            if (sheet.Placements.Any(p => p.Shape?.MarkTexts.Count > 0))
                warnings.Add("Chữ khắc vẫn còn trong bản vẽ gốc và chưa hiển thị thành đường trong Gia công.");
            Message = string.Join(" ", warnings);
            _sheet = sheet;
            Editor = editor;
            editor.PropertyChanged += OnEdit;
            return editor;
        }
        catch (InvalidDataException ex)
        {
            Message = ex.Message;
            return null;
        }
    }
}
