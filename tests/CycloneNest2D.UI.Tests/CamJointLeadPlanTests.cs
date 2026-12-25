using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamJointLeadPlanTests : IDisposable
{
    private static readonly CamLead Straight = new(CamLeadKind.Straight, 5, 45, 0);
    private static readonly CamLead Arc = new(CamLeadKind.Arc, 0, 90, 2);
    private readonly string _folder = Directory.CreateTempSubdirectory("CycloneJointLead-").FullName;
    private string Project => Path.Combine(_folder, "cam.nest2d");
    public void Dispose() => Directory.Delete(_folder, true);

    private MainViewModel Open()
    {
        var shape = new DxfShape("A", [.. ShapeOps.RectShape("A", 40, 20).Segments,
            new CircleSeg(10, 10, 3), new CircleSeg(32, 10, 2)],
            1, new Dictionary<string, int>(), [], 0, markSegments: [new LineSeg(16, 10, 25, 10)]);
        var sheet = new SheetResult { Index = 1, Width = 300, Height = 200, Material = "SS400", Thickness = 3 };
        sheet.Placements.Add(new Placement("A", 1, 20, 20, 40, 20, false, shape));
        sheet.Placements.Add(new Placement("A", 2, 80, 20, 40, 20, false, shape));
        sheet.Placements.Add(new Placement("A", 3, 140, 20, 20, 40, true, shape));
        sheet.Placements.Add(new Placement("B", 1, 2, 80, 8, 8, false));
        var result = new NestResult();
        result.Sheets.Add(sheet);
        ProjectStore.SaveWorkspace(Project, new NestSettings(),
            [PartItem.NewRect("A", 40, 20, 3), PartItem.NewRect("B", 8, 8, 1)],
            result, new SheetDefinition(300, 200, 2, 2), false, false, TimeSpan.Zero, null);
        var vm = new MainViewModel(new FakeDialogs());
        Assert.True(vm.OpenProject(Project));
        return vm;
    }

    [Fact]
    public void MovingResizingAndRemovingAJointUpdateSimulationWithIndependentUndo()
    {
        var vm = Open();
        var editor = Assert.IsType<CamEditor>(vm.OpenCam());
        var path = editor.Selected!;
        var original = editor.Simulation;
        editor.JointWidth = .8;
        editor.AddJoint(.1);
        Assert.Empty(editor.Error);
        Assert.Equal(0, editor.SelectedJoint);
        Assert.NotSame(original, editor.Simulation);
        Assert.Equal(.8, editor.Simulation.JointLength, 8);
        Assert.Equal(original.CutLength - .8, editor.Simulation.CutLength, 8);
        editor.MoveJoint(0, .2);
        editor.ResizeJoint(0, 2);
        var move = Assert.Single(editor.Simulation.Moves, m => m.Kind == CamMotion.Joint);
        Assert.Equal((43, 20), move.From);
        Assert.Equal((45, 20), move.To);
        editor.Reverse();
        var reversed = Assert.Single(editor.Simulation.Moves, m => m.Kind == CamMotion.Joint);
        Assert.Equal(move.To, reversed.From);
        Assert.Equal(move.From, reversed.To);
        int revision = editor.Revision;
        editor.SetStart(.2);
        Assert.Contains("điểm đầu", editor.Error);
        Assert.Equal(0, editor.StartOf(path));
        editor.MoveJoint(0, 1d / 3);
        Assert.Contains("góc", editor.Error);
        Assert.Equal(revision, editor.Revision);
        Assert.Equal(new CamJoint(.2, 2), Assert.Single(editor.Joints));
        editor.RemoveJoint(0);
        Assert.Empty(editor.Joints);
        editor.Undo();
        Assert.Equal(new CamJoint(.2, 2), Assert.Single(editor.Joints));
        editor.Undo();
        Assert.False(editor.Reversed(path));
        editor.Undo();
        Assert.Equal(new CamJoint(.2, .8), Assert.Single(editor.Joints));
        editor.Undo();
        Assert.Equal(new CamJoint(.1, .8), Assert.Single(editor.Joints));
        editor.Redo();
        Assert.Equal(new CamJoint(.2, .8), Assert.Single(editor.Joints));
    }

    [Fact]
    public void BatchScopesFilterByOperationPartAndOrientation()
    {
        var editor = Open().OpenCam()!;
        Assert.Equal(4, editor.Targets(CamScope.Sheet).Count);
        Assert.Equal(3, editor.Targets(CamScope.Identical).Count);
        Assert.Equal(2, editor.Targets(CamScope.SameAngle).Count);
        editor.Selected = editor.Paths.First(p => p.Kind == CamPathKind.Hole);
        Assert.Single(editor.Targets(CamScope.Path));
        Assert.Equal(2, editor.Targets(CamScope.Part).Count);
        Assert.Equal(4, editor.Targets(CamScope.SameAngle).Count);
        Assert.Equal(6, editor.Targets(CamScope.Identical).Count);
        editor.AutoJoints(CamScope.SameAngle, 1, .4, spacing: 5);
        Assert.Empty(editor.Error);
        foreach (var path in editor.Paths)
        {
            var joints = editor.Edits[path.Id].Joints;
            if (path.Kind == CamPathKind.Hole && path.PartIndex < 2)
                Assert.Equal((int)Math.Ceiling(path.Length / 5), joints?.Count);
            else Assert.Null(joints);
        }
        editor.ClearJoints(CamScope.Part);
        Assert.Equal(2, editor.Edits.Values.Count(e => e.Joints != null));
        editor.Undo();
        Assert.Equal(4, editor.Edits.Values.Count(e => e.Joints != null));
        editor.Undo();
        Assert.All(editor.Edits.Values, e => Assert.Null(e.Joints));
        Assert.False(editor.CanUndo);
        editor.Selected = editor.Paths.First(p => p.Kind == CamPathKind.Mark);
        editor.AddJoint(.3);
        Assert.NotEmpty(editor.Error);
        editor.ApplyLeads(CamScope.Sheet, Straight, null);
        Assert.NotEmpty(editor.Error);
        Assert.False(editor.CanUndo);
        Assert.True(editor.CanRedo);
    }

    [Fact]
    public void FailureOnLastPartLeavesWholeBatchGeometryAndHistoryUntouched()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        var original = editor.Simulation;
        Assert.Equal("B", editor.Targets(CamScope.Sheet)[^1].PartName);
        editor.AutoJoints(CamScope.Sheet, 2, 10);
        Assert.Contains("B #1", editor.Error);
        editor.ApplyLeads(CamScope.Sheet, Straight, null);
        Assert.Contains("B #1", editor.Error);
        Assert.Contains("mép tấm", editor.Error);
        Assert.All(editor.Edits.Values, e =>
        {
            Assert.Null(e.Joints);
            Assert.Null(e.LeadIn);
        });
        Assert.Equal(0, editor.Revision);
        Assert.False(editor.CanUndo);
        Assert.False(vm.IsProjectDirty);
        Assert.Same(original, editor.Simulation);
    }

    [Fact]
    public void AutoStartSkipsCornerWithOverlappingLeadsAndCommitsWholeBatchOnce()
    {
        var editor = Open().OpenCam()!;
        editor.ApplyLeads(CamScope.SameAngle, Straight, Straight);
        Assert.NotEmpty(editor.Error);
        Assert.False(editor.CanUndo);
        editor.ApplyLeads(CamScope.SameAngle, Straight, Straight, findStart: true);
        Assert.Empty(editor.Error);
        Assert.Equal(1, editor.Revision);
        Assert.Empty(editor.Review());
        foreach (var path in editor.Targets(CamScope.SameAngle))
        {
            var edit = editor.Edits[path.Id];
            Assert.NotEqual(0, edit.Start);
            var entry = CamTechnology.LeadPoints(path, edit, true);
            var exit = CamTechnology.LeadPoints(path, edit, false);
            Assert.Equal(entry[^1], exit[0]);
            Assert.NotEqual(entry[0], exit[^1]);
        }
        Assert.Equal(2, editor.Simulation.Moves.Count(m => m.Kind == CamMotion.LeadIn));
        editor.Undo();
        Assert.False(editor.CanUndo);
        Assert.All(editor.Edits.Values, e => Assert.Equal(new CamPathEdit(e.Id, 0, false), e));
        editor.Redo();
        Assert.Equal(2, editor.Simulation.Moves.Count(m => m.Kind == CamMotion.LeadOut));
    }

    [Fact]
    public void TwoLeadsCrossingInScrapAreRejectedBothInEditorAndOnReopen()
    {
        var vm = Open();
        var editor = vm.OpenCam()!;
        var parts = editor.Targets(CamScope.SameAngle);
        var lead = Straight with { Length = 11, Angle = 90 };
        editor.SetStart(CamGeometry.Project(parts[0], 60, 30).Fraction);
        editor.ApplyLeads(CamScope.Path, lead, null);
        Assert.Empty(editor.Error);
        editor.Selected = parts[1];
        editor.SetStart(CamGeometry.Project(parts[1], 80, 30).Fraction);
        var prior = editor.Simulation;
        editor.ApplyLeads(CamScope.Path, lead, null);
        Assert.NotEmpty(editor.Error);
        Assert.Same(prior, editor.Simulation);
        Assert.Null(editor.Edits[parts[1].Id].LeadIn);
        Assert.Equal(lead, editor.Edits[parts[0].Id].LeadIn);

        var edits = editor.Paths.Select(p => editor.Edits[p.Id]).Select(e =>
            e.Id == parts[1].Id ? e with { LeadIn = lead } : e).ToArray();
        string file = Path.Combine(_folder, "crossing.nest2d");
        ProjectStore.SaveWorkspace(file, vm.Settings, vm.Parts, vm.Result, vm.ResultSheet, false, false,
            TimeSpan.Zero, null, camPlans: [new CamPlan(editor.LayoutKey, edits)]);
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(file));
        var fresh = Assert.IsType<CamEditor>(reopened.OpenCam());
        Assert.True(fresh.PlanRejected);
        Assert.NotEmpty(reopened.Cam.Message);
        Assert.All(fresh.Edits.Values, e => Assert.Equal(new CamPathEdit(e.Id, 0, false), e));
    }

    [Fact]
    public void JointAndLeadPlansSurviveProjectRoundTripWithSameMachiningRoute()
    {
        var vm = Open();
        var sheet = vm.SelectedNestingPattern!.Sheet;
        var placements = sheet.Placements.ToArray();
        var editor = vm.OpenCam()!;
        string id = editor.Selected!.Id;
        editor.AutoJoints(CamScope.SameAngle, 2, .75);
        editor.SetStart(.125);
        editor.ApplyLeads(CamScope.Path, Arc, Straight);
        editor.Reverse();
        editor.Move(1);
        Assert.Empty(editor.Review());
        Assert.Equal(3, editor.Simulation.JointLength, 8);
        Assert.True(vm.IsProjectDirty);
        Assert.Equal(placements, sheet.Placements);
        Assert.False(sheet.IsModified);
        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(Project));
        var saved = Assert.IsType<CamEditor>(reopened.OpenCam());
        Assert.False(saved.PlanRejected);
        Assert.Equal(editor.Paths.Select(p => p.Id), saved.Paths.Select(p => p.Id));
        var edit = saved.Edits[id];
        Assert.Equal(.125, edit.Start);
        Assert.True(edit.Reversed);
        Assert.Equal(Arc, edit.LeadIn);
        Assert.Equal(Straight, edit.LeadOut);
        Assert.Equal(editor.Edits[id].Joints, edit.Joints);
        Assert.Equal(editor.Simulation.Moves, saved.Simulation.Moves);
        Assert.False(saved.CanUndo);
        Assert.False(reopened.IsProjectDirty);
    }
}
