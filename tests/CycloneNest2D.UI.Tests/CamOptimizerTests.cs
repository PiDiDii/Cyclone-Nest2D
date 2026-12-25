using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamOptimizerTests
{
    private static CamPath Rect(string id, int part, CamPathKind kind, double x, double y, double w, double h) =>
        new(id, part, id, kind, [(x, y), (x + w, y), (x + w, y + h), (x, y + h)], true);

    private static CamOptimizationRequest Request(CamPath[] paths, CamPathEdit[]? edits = null,
        IReadOnlyList<CamEdge>? edges = null)
    {
        var map = paths.ToDictionary(p => p.Id, p => new CamPathEdit(p.Id, 0, false));
        foreach (var edit in edits ?? []) map[edit.Id] = edit;
        return new(7, paths, map, edges ?? [], 1000, 1000);
    }

    [Theory]
    [InlineData(CamOptimizationMode.Quick)]
    [InlineData(CamOptimizationMode.Advanced)]
    [InlineData(CamOptimizationMode.Annealing)]
    public void ReducesTravelWithoutChangingGeometryOrIncreasingPierces(CamOptimizationMode mode)
    {
        CamPath[] paths = [
            Rect("A", 0, CamPathKind.Outer, 10, 10, 5, 5),
            Rect("B", 1, CamPathKind.Outer, 800, 10, 5, 5),
            Rect("C", 2, CamPathKind.Outer, 30, 10, 5, 5),
            Rect("D", 3, CamPathKind.Outer, 820, 10, 5, 5)
        ];
        var request = Request(paths);
        var result = CamOptimizer.Run(request, mode);
        Assert.True(result.Changed);
        Assert.True(result.After.Travel < result.Before.Travel);
        Assert.True(result.After.Pierces <= result.Before.Pierces);
        Assert.Equal(paths.Select(p => p.Id).Order(), result.Paths.Select(p => p.Id).Order());
        Assert.Equal(result.After, CamOptimizer.Measure(result.Paths, result.Edits, request.Shared));
    }

    [Theory]
    [InlineData(CamOptimizationMode.Advanced)]
    [InlineData(CamOptimizationMode.Annealing)]
    public void NestedContoursAndMarksPrecedeTheContoursThatReleaseThem(CamOptimizationMode mode)
    {
        var outer = Rect("outer", 0, CamPathKind.Outer, 10, 10, 100, 100);
        var hole = Rect("hole", 0, CamPathKind.Hole, 20, 20, 80, 80);
        var island = Rect("island", 1, CamPathKind.Outer, 30, 30, 20, 20);
        var mark = new CamPath("mark", 1, "mark", CamPathKind.Mark, [(35, 35), (40, 35)], false);
        var result = CamOptimizer.Run(Request([outer, hole, island, mark]), mode);
        var ids = result.Paths.Select(p => p.Id).ToList();
        Assert.True(result.Changed);
        Assert.True(ids.IndexOf("mark") < ids.IndexOf("island"));
        Assert.True(ids.IndexOf("island") < ids.IndexOf("hole"));
        Assert.True(ids.IndexOf("hole") < ids.IndexOf("outer"));
    }

    [Theory]
    [InlineData(CamOptimizationMode.Advanced)]
    [InlineData(CamOptimizationMode.Annealing)]
    public void LockedSlotAndStartRemainFixed(CamOptimizationMode mode)
    {
        CamPath[] paths = [
            Rect("A", 0, CamPathKind.Outer, 500, 10, 5, 5),
            Rect("B", 1, CamPathKind.Outer, 10, 10, 5, 5),
            Rect("C", 2, CamPathKind.Outer, 20, 10, 5, 5)
        ];
        var locked = new CamPathEdit("A", .25, true, OrderLocked: true, StartLocked: true);
        var result = CamOptimizer.Run(Request(paths, [locked]), mode);
        Assert.Equal("A", result.Paths[0].Id);
        Assert.Equal(locked, result.Edits["A"]);
    }

    [Theory]
    [InlineData(CamOptimizationMode.Advanced)]
    [InlineData(CamOptimizationMode.Annealing)]
    public void SharedEdgesAndJointsRemainValidAfterOptimization(CamOptimizationMode mode)
    {
        var a = Rect("A", 0, CamPathKind.Outer, 10, 10, 40, 30);
        var b = Rect("B", 1, CamPathKind.Outer, 50, 10, 40, 30);
        var c = Rect("C", 2, CamPathKind.Outer, 300, 10, 40, 30);
        var edges = CamRouting.FindEdges([a, b, c]);
        var joint = new CamJoint(.125, 1);
        var request = Request([c, a, b], [new("A", 0, false, [joint], StartLocked: true)], edges);
        var result = CamOptimizer.Run(request, mode);
        Assert.Equal(joint, Assert.Single(result.Edits["A"].Joints!));
        Assert.Equal(0, result.Edits["A"].Start);
        Assert.Equal(result.After, CamOptimizer.Measure(result.Paths, result.Edits, edges));
        var moves = CamRouting.Build(result.Paths, result.Edits, edges);
        Assert.Equal(30, moves.Where(m => m.Kind == CamMotion.Shared).Sum(m => m.Length), 6);
        Assert.Equal(1, moves.Where(m => m.Kind == CamMotion.Joint).Sum(m => m.Length), 6);
    }

    [Fact]
    public void SharedContoursWaitForBothPartsMarks()
    {
        var a = Rect("A", 0, CamPathKind.Outer, 10, 10, 40, 30);
        var b = Rect("B", 1, CamPathKind.Outer, 50, 10, 40, 30);
        var mark = new CamPath("mark", 1, "mark", CamPathKind.Mark, [(60, 20), (70, 20)], false);
        var edges = CamRouting.FindEdges([a, b]);
        var result = CamOptimizer.Run(Request([a, mark, b], edges: edges), CamOptimizationMode.Quick);
        var order = result.Paths.Select(p => p.Id).ToList();
        Assert.True(order.IndexOf("mark") < order.IndexOf("A"));
        Assert.True(order.IndexOf("mark") < order.IndexOf("B"));
    }

    [Fact]
    public void CancellationDoesNotReturnAPartialPlan()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var request = Request([Rect("A", 0, CamPathKind.Outer, 10, 10, 5, 5)]);
        Assert.Throws<OperationCanceledException>(() => CamOptimizer.Run(request, CamOptimizationMode.Advanced, cancel.Token));
    }
}
