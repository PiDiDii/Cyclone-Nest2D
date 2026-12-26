using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamEditorTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("CycloneCam-").FullName;
    private string Project => Path.Combine(_folder, "cam.nest2d");
    public void Dispose() => Directory.Delete(_folder, true);

    private MainViewModel Open(int sheets = 1, bool stale = false)
    {
        var result = new NestResult();
        var shape = new DxfShape("A", [.. ShapeOps.RectShape("A", 40, 20).Segments, new CircleSeg(10,10,3)],
            1, new Dictionary<string, int>(), [], 0, markSegments: [new LineSeg(20, 10, 30, 10)]);
        for (int i = 0; i < sheets; i++)
        {
            var sheet = new SheetResult { Index = i + 1, Width = 300, Height = 200, Material = "SS400", Thickness = 3 };
            sheet.Placements.Add(new Placement("A", 2*i+1, 20, 10, 40, 20, false, shape));
            sheet.Placements.Add(new Placement("A", 2*i+2, 80, i < 2 ? 10 : 60, 40, 20, false, shape));
            result.Sheets.Add(sheet);
        }
        ProjectStore.SaveWorkspace(Project, new NestSettings(), [PartItem.NewRect("A", 40, 20, sheets*2)],
            result, new SheetDefinition(300,200,2,2), stale, false, TimeSpan.Zero, null);
        var vm = new MainViewModel(new FakeDialogs());
        Assert.True(vm.OpenProject(Project));
        return vm;
    }

    [Fact]
    public void EditsPreserveSheetGeometryAndRestoreAcrossProjectSave()
    {
        var vm = Open();
        var sheet = vm.SelectedNestingPattern!.Sheet;
        var original = sheet.Placements.ToArray();
        var editor = Assert.IsType<CamEditor>(vm.OpenCam());
        Assert.False(vm.IsProjectDirty);
        Assert.False(editor.HasCustomOrder);
        var path = editor.Selected!;
        Assert.Equal(CamPathKind.Outer, path.Kind);
        editor.PickingStart = true;
        editor.SetStart(0.25);
        Assert.False(editor.PickingStart);
        var start = CamGeometry.PointAt(path, editor.StartOf(path));
        editor.Reverse();
        Assert.Equal(start, CamGeometry.PointAt(path, editor.StartOf(path)));
        Assert.False(editor.HasCustomOrder);
        editor.Move(1);
        Assert.True(editor.HasCustomOrder);
        Assert.Equal(6, editor.Sequence);
        Assert.True(vm.IsProjectDirty);
        Assert.False(sheet.IsModified);
        Assert.Equal(original, sheet.Placements);
        Assert.True(vm.SaveProject(false));
        Assert.False(vm.IsProjectDirty);

        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(Project));
        var saved = Assert.IsType<CamEditor>(reopened.OpenCam());
        Assert.Equal(editor.Paths.Select(p => p.Id), saved.Paths.Select(p => p.Id));
        Assert.True(saved.HasCustomOrder);
        Assert.True(saved.Reversed(saved.Paths[^1]));
        Assert.Equal(.25, saved.StartOf(saved.Paths[^1]));
        Assert.False(saved.CanUndo);
        Assert.False(reopened.IsProjectDirty);
        saved.ResetOrder();
        Assert.False(saved.HasCustomOrder);
        saved.Undo();
        Assert.True(saved.HasCustomOrder);
        saved.Redo();
        Assert.False(saved.HasCustomOrder);
    }

    [Fact]
    public void OptimizationLocksPersistAndStaleResultsAreRejected()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        var selected = editor.Selected!;
        var request = editor.PrepareOptimization();
        var result = CamOptimizer.Run(request, CamOptimizationMode.Quick);
        editor.LockSelectedOrder(true);
        editor.LockSelectedStart(true);
        Assert.True(editor.SelectedOrderLocked);
        Assert.True(editor.SelectedStartLocked);
        Assert.False(editor.ApplyOptimization(result with { Changed = true }));
        Assert.True(vm.SaveProject(false));

        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(Project));
        var saved = reopened.OpenCam()!;
        saved.Selected = saved.Paths.Single(p => p.Id == selected.Id);
        Assert.True(saved.SelectedOrderLocked);
        Assert.True(saved.SelectedStartLocked);
        saved.LockSelectedStart(false);
        Assert.False(saved.SelectedStartLocked);
        saved.Undo();
        Assert.True(saved.SelectedStartLocked);
    }

    [Fact]
    public void OrderStaysWithinOperationAndHistoryRestoresSelection()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        var path = editor.Selected!;
        Assert.False(editor.CanMoveUp);
        editor.Move(-1);
        editor.SetStart(double.NaN);
        editor.SetStart(-1);
        Assert.False(editor.CanUndo);
        editor.SetStart(.5);
        editor.Move(1);
        editor.Reverse();
        editor.Selected = editor.Paths[0];
        editor.Undo();
        Assert.Same(path, editor.Selected);
        Assert.False(editor.Reversed(path));
        Assert.Equal(6, editor.Sequence);
        editor.Undo();
        Assert.Equal(5, editor.Sequence);
        editor.Undo();
        Assert.Equal(0, editor.StartOf(path));
        Assert.False(editor.CanUndo);
        editor.Redo();
        editor.Redo();
        Assert.Equal(6, editor.Sequence);
        Assert.Equal(.5, editor.StartOf(path));
        editor.ResetSelected();
        Assert.False(editor.CanRedo);
        Assert.False(editor.CanReset);
        Assert.False(vm.UndoNestingEdit());
    }

    [Fact]
    public void AutoOrderUsesNearestEntryPerOperationAndRestoresManualOrder()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        var original = editor.Paths.ToArray();
        Assert.Equal(1, editor.PathNumbers[original[0].Id]);
        editor.Selected = original[0];
        editor.MoveTo(3);
        Assert.NotEmpty(editor.Error);
        Assert.False(editor.CanUndo);
        editor.MoveTo(2);
        Assert.Equal(2, editor.Sequence);
        Assert.Same(original[0], editor.Paths[1]);
        Assert.Equal(2, editor.PathNumbers[original[0].Id]);
        var manual = editor.Paths.ToArray();
        editor.AutoOrder();
        Assert.Same(original[0], editor.Paths[0]);
        Assert.Same(original[1], editor.Paths[1]);
        Assert.Same(original[3], editor.Paths[2]); // Hole nearest the end of the second Mark.
        Assert.Same(original[2], editor.Paths[3]);
        Assert.Equal(original.Select(p => p.Kind), editor.Paths.Select(p => p.Kind));
        Assert.Equal(1, editor.Sequence);
        editor.Undo();
        Assert.Equal(manual, editor.Paths);
        Assert.Equal(2, editor.PathNumbers[original[0].Id]);
        Assert.Equal(2, editor.Sequence);
        editor.Redo();
        Assert.Same(original[3], editor.Paths[2]);
        editor.ResetOrder();
        Assert.Equal(original, editor.Paths);
        Assert.All(editor.Paths, (p, i) => Assert.Equal(i + 1, editor.PathNumbers[p.Id]));
    }

    [Fact]
    public void PlaybackShowsActiveRowWithoutAffectingEditingSelectionOrPlan()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        var selected = editor.Selected;
        editor.Tool = CamTool.Simulation;
        editor.TrackPlayback(3);
        Assert.Equal(4, editor.DisplaySequence);
        Assert.Same(editor.Paths[3], editor.DisplayPath);
        editor.DisplayPath = editor.Paths[0];
        Assert.Same(selected, editor.Selected);
        editor.Tool = CamTool.Select;
        Assert.Same(selected, editor.DisplayPath);
        Assert.Equal(editor.Sequence, editor.DisplaySequence);
        Assert.False(vm.IsProjectDirty);
        Assert.Equal(0, editor.Revision);
    }

    [Fact]
    public void OpenMarksUseEndpointsOnly()
    {
        var editor = Open().OpenCam()!;
        var mark = editor.Paths[0];
        editor.Selected = mark;
        editor.PickingStart = true;
        editor.SetStart(.5);
        Assert.False(editor.PickingStart);
        Assert.Equal(0, editor.StartOf(mark));
        editor.Reverse();
        Assert.Equal(1, editor.StartOf(mark));
        Assert.Equal((50,20), CamGeometry.PointAt(mark, editor.StartOf(mark)));
        editor.Undo();
        Assert.Equal(0, editor.StartOf(mark));
    }

    [Fact]
    public void GroupedPatternsKeepIndependentPlansWhenSwitchedAndReopened()
    {
        var vm = Open(3);
        var group = Assert.Single(vm.SheetGroups);
        Assert.Equal(2, group.Patterns.Count);
        Assert.Equal(2, vm.SelectedNestingPattern!.Quantity);
        var first = vm.OpenCam()!;
        first.SetStart(.4);
        vm.SelectedNestingPattern = group.Patterns[1];
        var second = vm.OpenCam()!;
        Assert.NotEqual(first.LayoutKey, second.LayoutKey);
        Assert.Equal(0, second.StartOf(second.Selected!));
        second.Reverse();
        vm.SelectedNestingPattern = group.Patterns[0];
        var again = vm.OpenCam()!;
        Assert.Equal(.4, again.StartOf(again.Selected!));
        Assert.False(again.Reversed(again.Selected!));
        Assert.True(vm.SaveProject(false));
        var saved = ProjectStore.LoadWorkspace(vm.SelectedProjectGroup!.Path, new NestSettings(), []);
        Assert.Equal(2, saved.CamPlans.Count);
        Assert.True(vm.OpenProject(Project));
        vm.SelectedNestingPattern = vm.SheetGroups[0].Patterns[1];
        var restored = vm.OpenCam()!;
        Assert.True(restored.Reversed(restored.Selected!));
    }

    [Fact]
    public void MovingAPartInvalidatesOnlyItsLayoutAndNestingUndoRecoversIt()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        editor.SetStart(.33);
        Assert.Null(vm.TryMove(0, 22, 41));
        var moved = vm.OpenCam()!;
        Assert.NotEqual(editor.LayoutKey, moved.LayoutKey);
        Assert.Contains("kiểm tra", vm.Cam.Message);
        Assert.Equal(0, moved.StartOf(moved.Selected!));
        Assert.True(vm.UndoNestingEdit());
        var restored = vm.OpenCam()!;
        Assert.Equal(editor.LayoutKey, restored.LayoutKey);
        Assert.Equal(.33, restored.StartOf(restored.Selected!));
        Assert.True(vm.RedoNestingEdit());
        Assert.True(vm.SaveProject(false));
        Assert.Empty(ProjectStore.LoadWorkspace(vm.SelectedProjectGroup!.Path, new NestSettings(), []).CamPlans);
    }

    [Fact]
    public void GroupSwitchAndSaveAsRetainIndependentEditsOnIdenticalLayouts()
    {
        var vm = Open();
        var original = vm.OpenCam()!;
        original.SetStart(.42);
        Assert.True(vm.DuplicateProjectGroup());
        var copy = vm.OpenCam()!;
        Assert.NotSame(original, copy);
        Assert.Equal(.42, copy.StartOf(copy.Selected!));
        copy.Reverse();
        vm.SelectedProjectGroup = vm.ProjectGroups[0];
        var first = vm.OpenCam()!;
        Assert.False(first.Reversed(first.Selected!));
        Assert.Equal(.42, first.StartOf(first.Selected!));
        string newPath = Path.Combine(_folder, "copy.nest2d");
        var other = new MainViewModel(new FakeDialogs { SaveFile = newPath });
        Assert.True(other.OpenProject(Project));
        Assert.True(other.SaveProject(true));
        Assert.True(other.OpenProject(newPath));
        other.SelectedProjectGroup = other.ProjectGroups[1];
        var last = other.OpenCam()!;
        Assert.True(last.Reversed(last.Selected!));
        Assert.Equal(.42, last.StartOf(last.Selected!));
        Assert.False(other.IsProjectDirty);
    }

    [Fact]
    public void RejectsAnEntirePlanWhenOnePathDoesNotMatchTheLayout()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        var edits = editor.Paths.Select(p => new CamPathEdit(p.Id, 0, false)).ToArray();
        edits[0] = new CamPathEdit("unknown", 0, false);
        edits[^1] = edits[^1] with { Start = .9, Reversed = true };
        var path = Path.Combine(_folder, "changed.nest2d");
        ProjectStore.SaveWorkspace(path, vm.Settings, vm.Parts, vm.Result, vm.ResultSheet, false, false,
            TimeSpan.Zero, null, camPlans: [new CamPlan(editor.LayoutKey, edits)]);
        Assert.True(vm.OpenProject(path));
        var rejected = vm.OpenCam()!;
        Assert.True(rejected.PlanRejected);
        Assert.NotEmpty(vm.Cam.Message);
        Assert.All(rejected.Paths, p => Assert.False(rejected.Reversed(p)));
        Assert.All(rejected.Paths, p => Assert.Equal(0, rejected.StartOf(p)));
    }

    [Fact]
    public void OrderBatchAppliesAndCanUndoAfterSwitchingPatterns()
    {
        var vm = Open(3);
        var first = vm.OpenCam()!;
        var before = first.Paths.Select(p => p.Id).ToArray();
        var batch = vm.PrepareCamOrderBatch();
        Assert.Null(batch.ActiveResult);
        batch.Preview(new(CamOrderDirection.RightToLeft, CamInnerOrder.SmallFirst));
        Assert.Null(batch.Error);
        Assert.True(batch.ChangedCount > 0);
        var preview = Assert.IsType<CamOptimizationResult>(batch.ActiveResult);
        Assert.Equal(first.Revision, preview.Revision);
        Assert.Equal(before, first.Paths.Select(p => p.Id));
        Assert.All(preview.Paths, path => Assert.Same(path, first.Paths.Single(p => p.Id == path.Id)));
        Assert.False(first.CanUndo);
        Assert.True(vm.ApplyCamOrderBatch(batch, out var error), error);
        Assert.Equal(preview.Paths, first.Paths);
        Assert.True(vm.Cam.CanUndoOrderBatch);
        Assert.False(before.SequenceEqual(first.Paths.Select(p => p.Id)));

        var other = vm.SheetGroups.SelectMany(g => g.Patterns).Single(p => p.Quantity == 1);
        vm.SelectedNestingPattern = other;
        Assert.NotNull(vm.OpenCam());
        Assert.True(vm.UndoCamOrderBatch(out error), error);
        Assert.False(vm.Cam.CanUndoOrderBatch);
        var original = vm.SheetGroups.SelectMany(g => g.Patterns).Single(p => p.Quantity == 2);
        vm.SelectedNestingPattern = original;
        Assert.Equal(before, vm.OpenCam()!.Paths.Select(p => p.Id));
    }

    [Fact]
    public void CancellingAnOrderPreviewDiscardsThePreviousResultWithoutChangingThePlan()
    {
        var vm = Open(3);
        var editor = vm.OpenCam()!;
        var before = editor.Paths.ToArray();
        var batch = vm.PrepareCamOrderBatch();
        var options = new CamOrderOptions(CamOrderDirection.RightToLeft, CamInnerOrder.SmallFirst);
        batch.Preview(options);
        Assert.NotNull(batch.ActiveResult);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => batch.Preview(options, cancel.Token));
        Assert.Null(batch.ActiveResult);
        Assert.False(vm.ApplyCamOrderBatch(batch, out var error));
        Assert.NotEmpty(error!);
        Assert.Equal(before, editor.Paths);
        Assert.False(editor.CanUndo);
        Assert.False(vm.Cam.CanUndoOrderBatch);
    }

    [Fact]
    public void OrderBatchRejectsChangesMadeAfterPreview()
    {
        var vm = Open(3);
        var editor = vm.OpenCam()!;
        var batch = vm.PrepareCamOrderBatch();
        batch.Preview(new(CamOrderDirection.RightToLeft, CamInnerOrder.Nearest));
        editor.LockSelectedOrder(true);
        Assert.False(vm.ApplyCamOrderBatch(batch, out var error));
        Assert.NotEmpty(error!);
        Assert.False(vm.Cam.CanUndoOrderBatch);
    }

    [Fact]
    public void OrderBatchPersistsAllLayoutsAndLaterEditsInvalidateBatchUndo()
    {
        var vm = Open(3);
        Assert.NotNull(vm.OpenCam());
        var batch = vm.PrepareCamOrderBatch();
        batch.Preview(new(CamOrderDirection.RightToLeft, CamInnerOrder.Nearest));
        Assert.True(vm.ApplyCamOrderBatch(batch, out var error), error);
        var expected = vm.SheetGroups.SelectMany(g => g.Patterns).ToDictionary(p => p.Name, p =>
        {
            vm.SelectedNestingPattern = p;
            return vm.OpenCam()!.Paths.Select(path => path.Id).ToArray();
        });
        vm.OpenCam()!.LockSelectedStart(true);
        Assert.False(vm.Cam.CanUndoOrderBatch);
        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(Project));
        foreach (var pattern in reopened.SheetGroups.SelectMany(g => g.Patterns))
        {
            reopened.SelectedNestingPattern = pattern;
            Assert.Equal(expected[pattern.Name], reopened.OpenCam()!.Paths.Select(p => p.Id));
        }
    }

    [Fact]
    public void EmptyAndStaleProjectsHaveNoEditor()
    {
        var empty = new MainViewModel(new FakeDialogs());
        Assert.Null(empty.OpenCam());
        Assert.NotEmpty(empty.Cam.Message);
        Assert.NotEmpty(empty.CheckCamPattern());
        var stale = Open(stale: true);
        Assert.Null(stale.OpenCam());
        Assert.Contains("Nesting", stale.Cam.Message);
        Assert.NotEmpty(stale.CheckCamPattern());
    }
}
