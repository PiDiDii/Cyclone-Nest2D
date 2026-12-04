using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed partial class MainViewModel
{
    private const int NestingHistoryLimit = 30;
    private readonly List<NestingEditSnapshot> _nestingUndo = new();
    private readonly List<NestingEditSnapshot> _nestingRedo = new();

    private sealed record NestingEditSnapshot(NestResult? Result, SheetDefinition? Definition,
        bool IsStale, bool IsEdited, int SelectedSheetIndex, int[] Selection, int PrimarySelection,
        Dictionary<SheetResult, Dictionary<int, string>> PlacementErrors);

    private NestingEditSnapshot CaptureNestingEdit()
    {
        NestResult? copy = null;
        var errors = new Dictionary<SheetResult, Dictionary<int, string>>();
        if (Result is { } result)
        {
            copy = new NestResult { Strategy = result.Strategy };
            copy.Notes.AddRange(result.Notes);
            copy.Unplaced.AddRange(result.Unplaced);
            foreach (var sheet in result.Sheets)
            {
                var snapshot = new SheetResult
                {
                    Index = sheet.Index,
                    Width = sheet.Width,
                    Height = sheet.Height,
                    Margin = sheet.Margin,
                    Spacing = sheet.Spacing,
                    Material = sheet.Material,
                    Thickness = sheet.Thickness,
                    StockName = sheet.StockName,
                    IsModified = sheet.IsModified
                };
                snapshot.Placements.AddRange(sheet.Placements);
                copy.Sheets.Add(snapshot);
                if (_manualPlacementErrors.TryGetValue(sheet, out var sheetErrors))
                    errors.Add(snapshot, new Dictionary<int, string>(sheetErrors));
            }
        }
        int sheetIndex = SelectedSheet == null ? -1 : Sheets.IndexOf(SelectedSheet);
        return new NestingEditSnapshot(copy, _resultSheet, IsStale, IsEdited, sheetIndex,
            _selectedPlacementIndices.ToArray(), SelectedPlacement, errors);
    }

    private void RememberNestingEdit(NestingEditSnapshot before)
    {
        if (_nestingUndo.Count == NestingHistoryLimit) _nestingUndo.RemoveAt(0);
        _nestingUndo.Add(before);
        _nestingRedo.Clear();
    }

    private void ResetNestingHistory()
    {
        _nestingUndo.Clear();
        _nestingRedo.Clear();
    }

    public bool UndoNestingEdit() => ApplyNestingHistory(_nestingUndo, _nestingRedo, "Đã hoàn tác chỉnh sửa nesting.");

    public bool RedoNestingEdit() => ApplyNestingHistory(_nestingRedo, _nestingUndo, "Đã làm lại chỉnh sửa nesting.");

    private bool ApplyNestingHistory(List<NestingEditSnapshot> from, List<NestingEditSnapshot> to, string status)
    {
        if (!IsIdle || from.Count == 0) return false;
        to.Add(CaptureNestingEdit());
        var snapshot = from[^1];
        from.RemoveAt(from.Count - 1);

        ClearResult();
        _resultSheet = snapshot.Definition;
        OnPropertyChanged(nameof(ResultSheet));
        Result = snapshot.Result;
        IsStale = snapshot.IsStale;
        IsEdited = snapshot.IsEdited;
        foreach (var (sheet, errors) in snapshot.PlacementErrors)
            _manualPlacementErrors.Add(sheet, errors);
        if (Result != null)
        {
            foreach (var sheet in Result.Sheets) Sheets.Add(new SheetItem(sheet));
            RefreshSheetGroups();
            if (snapshot.SelectedSheetIndex >= 0 && snapshot.SelectedSheetIndex < Sheets.Count)
                SelectedSheet = Sheets[snapshot.SelectedSheetIndex];
            if (_resultSheet != null) Summary = ReportBuilder.Summary(Result, _resultSheet);
        }
        SetSelectedPlacements(snapshot.Selection, snapshot.PrimarySelection);
        RebuildScene();
        IsProjectDirty = true;
        Status = status;
        UpdateActiveGroupSummary();
        RaiseCommands();
        return true;
    }
}
