using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamSharedPlanTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("CycloneCamShared-").FullName;
    private string Project => Path.Combine(_folder, "shared.nest2d");
    public void Dispose() => Directory.Delete(_folder, true);

    private (MainViewModel Vm, CamEditor Editor) Open(int count = 2, double verticalShift = 0)
    {
        var result = new NestResult();
        var sheet = new SheetResult { Index = 1, Width = 300, Height = 200, Material = "SS400", Thickness = 3 };
        for (int i = 0; i < count; i++)
            sheet.Placements.Add(new Placement("R", i + 1, 20 + i * 40, 20 + i * verticalShift, 40, 20, false));
        result.Sheets.Add(sheet);
        ProjectStore.SaveWorkspace(Project, new NestSettings(), [PartItem.NewRect("R", 40, 20, count)],
            result, new SheetDefinition(300, 200, 2, 0), false, false, TimeSpan.Zero, null);
        var vm = new MainViewModel(new FakeDialogs());
        Assert.True(vm.OpenProject(Project));
        return (vm, Assert.IsType<CamEditor>(vm.OpenCam()));
    }

    [Fact]
    public void SharedSelectionAndKerfAreAtomicAndUndoRestoresTheRoute()
    {
        var (vm, editor) = Open(3);
        var sheet = vm.SelectedNestingPattern!.Sheet;
        var original = sheet.Placements.ToArray();
        editor.Tool = CamTool.Edges;
        Assert.Equal(2, editor.Edges.Count);
        Assert.NotEmpty(editor.Review());
        var initial = editor.Simulation;
        Assert.Equal(360, initial.CutLength, 8);
        editor.SetAllEdges(true, .15);
        Assert.NotEmpty(editor.Error);
        Assert.Empty(editor.EnabledEdges);
        editor.SetKerf(double.NaN);
        Assert.NotEmpty(editor.Error);
        Assert.Equal(0, editor.Kerf);
        Assert.False(editor.CanUndo);
        Assert.False(vm.IsProjectDirty);

        editor.ToggleEdge(0);
        Assert.Equal(editor.SelectedEdge, Assert.Single(editor.EnabledEdges));
        Assert.Equal(340, editor.Simulation.CutLength, 8);
        editor.SetAllEdges(true, 0);
        var all = editor.Simulation;
        Assert.NotSame(initial, all);
        Assert.Empty(editor.Review());
        Assert.Equal(40, all.SharedLength, 8);
        Assert.Equal(320, all.CutLength, 8);
        editor.SetKerf(.2);
        Assert.NotEmpty(editor.Error);
        Assert.Same(all, editor.Simulation);
        Assert.Equal(0, editor.Kerf);
        editor.Undo();
        Assert.Single(editor.EnabledEdges);
        Assert.Equal(20, editor.Simulation.SharedLength, 8);
        editor.Redo();
        Assert.Equal(all.Moves, editor.Simulation.Moves);
        editor.SetAllEdges(false, .2);
        Assert.Empty(editor.EnabledEdges);
        Assert.Equal(.2, editor.Kerf);
        Assert.Equal(initial.Moves, editor.Simulation.Moves);
        Assert.True(vm.IsProjectDirty);
        Assert.False(sheet.IsModified);
        Assert.Equal(original, sheet.Placements);
        Assert.True(vm.SaveProject(false));
        Assert.True(vm.OpenProject(Project));
        var restored = Assert.IsType<CamEditor>(vm.OpenCam());
        Assert.Equal(.2, restored.Kerf);
        Assert.Empty(restored.EnabledEdges);
    }

    [Fact]
    public void DistributionFindsAnEqualPitchAwayFromActiveEdgesOrRejectsTheWholeBatch()
    {
        var (_, editor) = Open();
        editor.SetAllEdges(true, 0);
        editor.AutoJoints(CamScope.Sheet, 4, .8);
        Assert.Empty(editor.Error);
        Assert.Equal(6.4, editor.Simulation.JointLength, 8);
        var moves = editor.Simulation.Moves;
        foreach (var path in editor.Paths)
        {
            var centers = editor.Edits[path.Id].Joints!;
            Assert.Equal(4, centers.Count);
            for (int i = 1; i < centers.Count; i++)
                Assert.Equal(.25, centers[i].Fraction - centers[i - 1].Fraction, 8);
            Assert.All(centers, j => Assert.True(Math.Abs(CamGeometry.PointAt(path, j.Fraction).X - 60) > .4));
        }
        editor.AutoJoints(CamScope.Sheet, 6, .8);
        Assert.NotEmpty(editor.Error);
        Assert.Same(moves, editor.Simulation.Moves);
    }

    [Fact]
    public void JointWidthConflictsEvenWhenItsCenterIsOutsideTheSharedPortion()
    {
        var (_, editor) = Open(verticalShift: 10);
        editor.Tool = CamTool.Edges;
        var edge = Assert.Single(editor.Edges);
        Assert.Equal(10, edge.Length, 8);
        var path = editor.Selected!;
        double near = CamGeometry.Project(path, 60, 29.6).Fraction;
        editor.JointWidth = 1;
        editor.AddJoint(near);
        Assert.Single(editor.Joints);
        int revision = editor.Revision;
        editor.SetAllEdges(true, 0);
        Assert.NotEmpty(editor.Error);
        Assert.Empty(editor.EnabledEdges);
        Assert.Equal(revision, editor.Revision);
        editor.ResizeJoint(0, .4);
        editor.ToggleEdge(0);
        Assert.Single(editor.EnabledEdges);
        editor.ResizeJoint(0, 1);
        Assert.NotEmpty(editor.Error);
        Assert.Equal(.4, Assert.Single(editor.Joints).Width);
        editor.Selected = editor.Paths[1];
        editor.AddJoint(CamGeometry.Project(editor.Selected, 60, 35).Fraction);
        Assert.NotEmpty(editor.Error);
        Assert.Empty(editor.Joints);
        Assert.Equal(.4, editor.Simulation.JointLength, 8);
        Assert.Equal(229.6, editor.Simulation.CutLength, 8);
    }

    [Fact]
    public void LeadCannotStartOnSharedLineAndReorderingReassignsItsSinglePassAfterSave()
    {
        var (vm, editor) = Open();
        var left = editor.Selected!;
        var right = editor.Paths[1];
        editor.SetAllEdges(true, 0);
        var lead = new CamLead(CamLeadKind.Straight, 4, 45, 2);
        double onEdge = CamGeometry.Project(left, 60, 30).Fraction;
        editor.SetStart(onEdge);
        editor.ApplyLeads(CamScope.Path, lead, null);
        Assert.NotEmpty(editor.Error);
        Assert.Null(editor.Edits[left.Id].LeadIn);
        double start = CamGeometry.Project(left, 40, 20).Fraction;
        editor.SetStart(start);
        editor.ApplyLeads(CamScope.Path, lead, null);
        Assert.Equal(lead, editor.Edits[left.Id].LeadIn);
        editor.SetStart(onEdge);
        Assert.NotEmpty(editor.Error);
        Assert.Equal(start, editor.StartOf(left));
        editor.AddJoint(CamGeometry.Project(left, 40, 40).Fraction);
        var joint = Assert.Single(editor.Joints);
        Assert.Equal(left.Id, Assert.Single(editor.Simulation.Moves, m => m.Kind == CamMotion.Shared).PathId);
        editor.MoveTo(2);
        var route = editor.Simulation;
        Assert.Equal(right.Id, Assert.Single(route.Moves, m => m.Kind == CamMotion.Shared).PathId);
        Assert.True(vm.SaveProject(false));

        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(Project));
        var restored = Assert.IsType<CamEditor>(reopened.OpenCam());
        Assert.False(restored.PlanRejected);
        Assert.Equal(Assert.Single(editor.EnabledEdges).Id, Assert.Single(restored.EnabledEdges).Id);
        Assert.Equal(lead, restored.Edits[left.Id].LeadIn);
        Assert.Equal(joint, Assert.Single(restored.Edits[left.Id].Joints!));
        Assert.Equal(route.Moves, restored.Simulation.Moves);
        Assert.False(restored.CanUndo);
        Assert.False(reopened.IsProjectDirty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IncompatibleEdgeOrJointRejectsWholeSavedPlan(bool unknownEdge)
    {
        var (vm, editor) = Open();
        var edits = editor.Paths.Select(p => new CamPathEdit(p.Id, 0, true)).ToArray();
        if (!unknownEdge)
            edits[0] = edits[0] with { Joints = [new CamJoint(CamGeometry.Project(editor.Paths[0], 60, 30).Fraction, 1)] };
        string edge = unknownEdge ? "unknown" : Assert.Single(editor.Edges).Id;
        var path = Path.Combine(_folder, "incompatible.nest2d");
        ProjectStore.SaveWorkspace(path, vm.Settings, vm.Parts, vm.Result, vm.ResultSheet, false, false,
            TimeSpan.Zero, null, camPlans: [new CamPlan(editor.LayoutKey, edits, [edge])]);
        Assert.True(vm.OpenProject(path));
        var fresh = Assert.IsType<CamEditor>(vm.OpenCam());
        Assert.True(fresh.PlanRejected);
        Assert.NotEmpty(vm.Cam.Message);
        Assert.Empty(fresh.EnabledEdges);
        Assert.Empty(fresh.Joints);
        Assert.All(fresh.Paths, p => Assert.False(fresh.Reversed(p)));
        Assert.Equal(240, fresh.Simulation.CutLength, 8);
    }

    [Fact]
    public void SeekInterpolatesDistanceAndStepGroupsConsecutiveChordsWithinOneAction()
    {
        var playback = new CamSimulation([
            new(CamMotion.Travel, "M", (0, 0), (4, 0)),
            new(CamMotion.Mark, "M", (4, 0), (4, 3)),
            new(CamMotion.LeadIn, "A", (4, 3), (5, 3)),
            new(CamMotion.LeadIn, "A", (5, 3), (5, 5)),
            new(CamMotion.Cut, "A", (5, 5), (7, 5)),
            new(CamMotion.Joint, "A", (7, 5), (9, 5)),
            new(CamMotion.Shared, "A", (9, 5), (9, 8)),
            new(CamMotion.Cut, "A", (9, 8), (9, 9)),
            new(CamMotion.Cut, "B", (9, 9), (9, 11))]);
        Assert.Equal(20, playback.Length);
        Assert.Equal(4, playback.TravelLength);
        Assert.Equal(3, playback.MarkLength);
        Assert.Equal(2, playback.JointLength);
        Assert.Equal(3, playback.SharedLength);
        Assert.Equal(11, playback.CutLength);
        playback.Seek(.45);
        Assert.Equal((5, 4), playback.Position);
        playback.Step(false);
        Assert.Equal((4, 3), playback.Position);
        Assert.Equal(2, playback.Index);
        playback.Step(true);
        Assert.Equal(CamMotion.Cut, playback.Current!.Kind);
        Assert.Equal(.5, playback.Progress);
        playback.Step(false);
        Assert.Equal(.35, playback.Progress);
        playback.Seek(.85);
        playback.Step(true);
        Assert.Equal("B", playback.Current!.PathId);
        playback.Step(true);
        Assert.Equal((9, 11), playback.Position);
        Assert.Equal(1, playback.Progress);
        playback.Seek(double.NaN);
        Assert.Equal(1, playback.Progress);
        playback.Seek(-2);
        playback.Step(false);
        Assert.Equal((0, 0), playback.Position);
        Assert.Equal(0, playback.Progress);
    }
}
