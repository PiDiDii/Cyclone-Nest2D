using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamOrderPlannerTests
{
    private static CamPath Rect(string id, int part, CamPathKind kind, double x, double y, double w, double h) =>
        new(id, part, id, kind, [(x, y), (x + w, y), (x + w, y + h), (x, y + h)], true);

    private static CamOptimizationRequest Request(CamPath[] paths) =>
        new(3, paths, paths.ToDictionary(p => p.Id, p => new CamPathEdit(p.Id, 0, false)), [], 500, 300);

    [Theory]
    [InlineData(CamOrderDirection.LeftToRight, "A", "B", "C")]
    [InlineData(CamOrderDirection.RightToLeft, "C", "B", "A")]
    [InlineData(CamOrderDirection.TopToBottom, "B", "C", "A")]
    [InlineData(CamOrderDirection.BottomToTop, "A", "C", "B")]
    [InlineData(CamOrderDirection.Nesting, "B", "A", "C")]
    public void DirectionsOrderPartsByTheirCoordinates(CamOrderDirection direction, string a, string b, string c)
    {
        var paths = new[] {
            Rect("B", 0, CamPathKind.Outer, 100, 200, 20, 20),
            Rect("A", 1, CamPathKind.Outer, 10, 10, 20, 20),
            Rect("C", 2, CamPathKind.Outer, 200, 100, 20, 20)
        };
        var proposal = CamOrderPlanner.Plan(Request(paths), new(direction, CamInnerOrder.Nearest));
        Assert.Null(proposal.Error);
        Assert.Equal(new[] { a, b, c }, proposal.Result!.Paths.Select(p => p.Id));
    }

    [Fact]
    public void HoleAndMarkPrecedeReleaseAndSmallHolesComeFirst()
    {
        var paths = new[] {
            Rect("outer", 0, CamPathKind.Outer, 10, 10, 90, 90),
            Rect("large", 0, CamPathKind.Hole, 20, 20, 20, 20),
            Rect("small", 0, CamPathKind.Hole, 60, 60, 5, 5),
            new CamPath("mark", 0, "mark", CamPathKind.Mark, [(40, 50), (45, 50)], false)
        };
        var result = CamOrderPlanner.Plan(Request(paths), new(CamOrderDirection.Nesting, CamInnerOrder.SmallFirst)).Result!;
        Assert.Equal(new[] { "mark", "small", "large", "outer" }, result.Paths.Select(p => p.Id));
        Assert.True(result.After.Pierces <= result.Before.Pierces);
    }

    [Fact]
    public void ImpossibleLockAndCancellationDoNotProducePartialPlan()
    {
        var outer = Rect("outer", 0, CamPathKind.Outer, 10, 10, 90, 90);
        var hole = Rect("hole", 0, CamPathKind.Hole, 20, 20, 20, 20);
        var request = Request([outer, hole]);
        var edits = request.Edits.ToDictionary(p => p.Key, p => p.Value);
        edits["outer"] = edits["outer"] with { OrderLocked = true };
        var result = CamOrderPlanner.Plan(request with { Edits = edits }, new(CamOrderDirection.Nearest, CamInnerOrder.Nearest));
        Assert.Null(result.Result);
        Assert.NotNull(result.Error);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => CamOrderPlanner.Plan(request,
            new(CamOrderDirection.Nearest, CamInnerOrder.Nearest), cancel.Token));
    }

    [Fact]
    public void PrerequisiteOfLockedSlotIsScheduledBeforePreferredOtherPart()
    {
        var other = Rect("other", 1, CamPathKind.Outer, 1, 1, 5, 5);
        var outer = Rect("outer", 0, CamPathKind.Outer, 100, 100, 90, 90);
        var hole = Rect("hole", 0, CamPathKind.Hole, 110, 110, 20, 20);
        var request = Request([other, outer, hole]);
        var edits = request.Edits.ToDictionary(p => p.Key, p => p.Value);
        edits["outer"] = edits["outer"] with { OrderLocked = true };
        var proposal = CamOrderPlanner.Plan(request with { Edits = edits }, new(CamOrderDirection.Nearest, CamInnerOrder.Nearest));
        Assert.Null(proposal.Error);
        Assert.Equal(new[] { "hole", "outer", "other" }, proposal.Result!.Paths.Select(p => p.Id));
    }
}
