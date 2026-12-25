using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamRoutingTests
{
    private static CamPath Rect(string id, int part, double x, double y, double w, double h) =>
        new(id, part, id, CamPathKind.Outer, [(x, y), (x + w, y), (x + w, y + h), (x, y + h)], true);

    private static IReadOnlyList<CamMove> Route(CamPath[] paths, IReadOnlyList<CamEdge> enabled,
        params CamPathEdit[] edits) => CamRouting.Build(paths, edits.ToDictionary(e => e.Id), enabled);

    private static void CheckContinuity(IReadOnlyList<CamMove> moves)
    {
        (double X, double Y) head = (0, 0);
        foreach (var move in moves)
        {
            Assert.Equal(head.X, move.From.X, 7);
            Assert.Equal(head.Y, move.From.Y, 7);
            Assert.True(move.Length > 0);
            head = move.To;
        }
    }

    [Fact]
    public void ExactEdgeHasStableIdAndIsCutOnceInTheCurrentOrder()
    {
        var a = Rect("A", 0, 0, 0, 60, 40);
        var b = Rect("B", 1, 60, 0, 70, 40);
        var edge = Assert.Single(CamRouting.FindEdges([a, b]));
        Assert.Equal(edge, Assert.Single(CamRouting.FindEdges([b, a])));
        Assert.Equal((60, 0), edge.Start);
        Assert.Equal((60, 40), edge.End);
        Assert.Equal(60, edge.FirstOffset);
        Assert.Equal(180, edge.SecondOffset);
        Assert.Equal(420, Route([a, b], []).Where(m => m.Kind == CamMotion.Cut).Sum(m => m.Length));

        foreach (CamPath[] order in new[] { new[] { a, b }, new[] { b, a } })
        {
            var moves = Route(order, [edge]);
            CheckContinuity(moves);
            var shared = Assert.Single(moves, m => m.Kind == CamMotion.Shared);
            Assert.Equal(order[0].Id, shared.PathId);
            Assert.Equal(40, shared.Length);
            Assert.Equal(380, moves.Where(m => m.Kind != CamMotion.Travel).Sum(m => m.Length));
        }
    }

    [Fact]
    public void SkippingFirstSpanTravelsDirectlyToNextCut()
    {
        var a = Rect("A", 0, 0, 0, 60, 40);
        var b = Rect("B", 1, 60, 0, 70, 40);
        var moves = Route([a, b], CamRouting.FindEdges([a, b]), new CamPathEdit("B", 0, true));
        CheckContinuity(moves);
        var travel = Assert.Single(moves, m => m.Kind == CamMotion.Travel);
        Assert.Equal((0, 0), travel.From);
        Assert.Equal((60, 40), travel.To);
        Assert.Equal((60, 0), moves[^1].To);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PartialOverlapPreservesRemaindersAndWorksWithEitherWinding(bool clockwise)
    {
        var a = Rect("A", 0, 0, 0, 10, 40);
        var b = clockwise
            ? new CamPath("B", 1, "B", CamPathKind.Outer, [(10, 10), (10, 30), (20, 30), (20, 10)], true)
            : Rect("B", 1, 10, 10, 10, 20);
        var edge = Assert.Single(CamRouting.FindEdges([a, b]));
        Assert.Equal(20, edge.Length);
        Assert.Equal(20, edge.FirstOffset);
        Assert.Equal(clockwise ? 0 : 40, edge.SecondOffset);
        var moves = Route([b, a], [edge]);
        CheckContinuity(moves);
        var skip = Assert.Single(moves, m => m.Kind == CamMotion.Travel && m.From == (10d, 10d) && m.To == (10d, 30d));
        Assert.Equal("A", skip.PathId);
        Assert.Contains(moves, m => m.Kind == CamMotion.Cut && m.From == (10d, 0d) && m.To == (10d, 10d));
        Assert.Contains(moves, m => m.Kind == CamMotion.Cut && m.From == (10d, 30d) && m.To == (10d, 40d));
        Assert.Equal(140, moves.Where(m => m.Kind != CamMotion.Travel).Sum(m => m.Length));
    }

    [Fact]
    public void ChangedStartSplitsSharedSpanWithoutCuttingItTwice()
    {
        var a = Rect("A", 0, 0, 0, 10, 40);
        var b = Rect("B", 1, 10, 10, 10, 20);
        var moves = Route([a, b], CamRouting.FindEdges([a, b]), new CamPathEdit("A", .3, true));
        CheckContinuity(moves);
        var shared = moves.Where(m => m.Kind == CamMotion.Shared).ToArray();
        Assert.Equal(2, shared.Length);
        Assert.Equal((10, 20), shared[0].From);
        Assert.Equal((10, 10), shared[0].To);
        Assert.Equal((10, 30), shared[1].From);
        Assert.Equal((10, 20), shared[1].To);
        Assert.Equal(20, shared.Sum(m => m.Length));
    }

    [Fact]
    public void DiagonalAcrossOriginIsDetectedButTinyParallelGapsAndPointContactsAreIgnored()
    {
        var a = new CamPath("A", 0, "A", CamPathKind.Outer, [(-3, -4), (3, 4), (-3, 4)], true);
        var b = new CamPath("B", 1, "B", CamPathKind.Outer, [(3, 4), (-3, -4), (3, -4)], true);
        var diagonal = Assert.Single(CamRouting.FindEdges([a, b]));
        Assert.Equal(10, diagonal.Length, 9);
        var rect = Rect("C", 2, 0, 0, 10, 10);
        Assert.Empty(CamRouting.FindEdges([rect, Rect("D", 3, 10.000001, 0, 10, 10)]));
        Assert.Empty(CamRouting.FindEdges([rect, Rect("D", 3, 10, 10, 10, 10)]));
        Assert.Empty(CamRouting.FindEdges([rect, Rect("D", 3, 0, 0, 10, 10)]));
    }

    [Fact]
    public void OnlyTrueOuterLinesOfDifferentPartsAreEligible()
    {
        var a = Rect("A", 0, 0, 0, 60, 40);
        var b = Rect("B", 1, 60, 0, 70, 40);
        Assert.Empty(CamRouting.FindEdges([a, b with { Kind = CamPathKind.Hole }]));
        Assert.Empty(CamRouting.FindEdges([a, b with { Kind = CamPathKind.Mark }]));
        Assert.Empty(CamRouting.FindEdges([a, b with { PartIndex = a.PartIndex }]));
        Assert.Empty(CamRouting.FindEdges([a, b with { StraightSegments = [true, true, true, false] }]));
    }

    [Fact]
    public void MixedDxfRetainsRealLineButDoesNotAdmitAChordOfTheArc()
    {
        var shape = new DxfShape("D", [new ArcSeg(20, 0, 20, 0, Math.PI), new LineSeg(0, 0, 40, 0)],
            1, new Dictionary<string, int>(), [], 0);
        var sheet = new SheetResult { Width = 200, Height = 200 };
        sheet.Placements.Add(new Placement("D", 1, 30, 30, 40, 20, false, shape));
        var path = Assert.Single(CamGeometry.Build(sheet));
        var real = Assert.Single(CamRouting.FindEdges([path, Rect("R", 1, 30, 10, 40, 20)]));
        Assert.Equal(40, real.Length, 8);
        int i = Enumerable.Range(0, path.Points.Count).First(i => path.Points[i].Y > 31);
        var a = path.Points[i];
        var b = path.Points[(i + 1) % path.Points.Count];
        var triangle = new CamPath("T", 1, "T", CamPathKind.Outer,
            [b, a, (a.X + b.X - 50, a.Y + b.Y - 30)], true);
        Assert.Single(CamRouting.FindEdges([path with { StraightSegments = null }, triangle]));
        Assert.Empty(CamRouting.FindEdges([path, triangle]));
    }

    [Fact]
    public void JointWrappingOriginalSeamStaysInPlaceAfterChangingStartAndDirection()
    {
        var path = new CamPath("A", 0, "A", CamPathKind.Outer,
            [(5, 0), (10, 0), (10, 40), (0, 40), (0, 0)], true);
        var edit = new CamPathEdit("A", .2, true, [new CamJoint(0, 4)]);
        var moves = Route([path], [], edit);
        CheckContinuity(moves);
        Assert.Equal((10, 15), moves[0].To);
        Assert.Equal(moves[0].To, moves[^1].To);
        Assert.Single(moves, m => m.Kind == CamMotion.Travel);
        var joints = moves.Where(m => m.Kind == CamMotion.Joint).ToArray();
        Assert.Equal(2, joints.Length);
        Assert.Equal((7, 0), joints[0].From);
        Assert.Equal((3, 0), joints[1].To);
        Assert.Equal(4, joints.Sum(m => m.Length));
        Assert.Equal(96, moves.Where(m => m.Kind == CamMotion.Cut).Sum(m => m.Length));
    }

    [Fact]
    public void ReversingOpenMarkStartsAtItsLastPointAndNeverClosesIt()
    {
        var path = new CamPath("M", 0, "M", CamPathKind.Mark, [(2, 1), (2, 4), (5, 4)], false);
        var moves = Route([path], [], new CamPathEdit("M", 1, true));
        CheckContinuity(moves);
        Assert.Equal([CamMotion.Travel, CamMotion.Mark, CamMotion.Mark], moves.Select(m => m.Kind));
        Assert.Equal((5, 4), moves[0].To);
        Assert.Equal((2, 4), moves[1].To);
        Assert.Equal((2, 1), moves[2].To);
    }

    [Fact]
    public void LeadsMeetAtStartInTravelOrderAndDoNotCreateExtraJumps()
    {
        var path = Rect("A", 0, 30, 20, 40, 10);
        var edit = new CamPathEdit("A", .2, true, [new CamJoint(.7, 2)],
            new CamLead(CamLeadKind.Straight, 4, 45, 2), new CamLead(CamLeadKind.Arc, 3, 60, 2));
        var moves = Route([path], [], edit);
        CheckContinuity(moves);
        Assert.Single(moves, m => m.Kind == CamMotion.Travel);
        Assert.Equal(CamMotion.LeadIn, moves[1].Kind);
        Assert.Equal(4, moves[1].Length, 8);
        Assert.Equal((50, 20), moves[1].To);
        Assert.Equal((50, 20), moves.First(m => m.Kind == CamMotion.LeadOut).From);
        Assert.Equal(CamMotion.LeadOut, moves[^1].Kind);
        Assert.Equal(98, moves.Where(m => m.Kind == CamMotion.Cut).Sum(m => m.Length), 8);
    }

    [Fact]
    public void DuplicateEdgesOrConflictingJointCannotSilentlyChangeCutDistance()
    {
        var a = Rect("A", 0, 0, 0, 10, 40);
        var b = Rect("B", 1, 10, 10, 10, 20);
        var edge = Assert.Single(CamRouting.FindEdges([a, b]));
        Assert.Throws<InvalidDataException>(() => Route([a, b], [edge, edge]));
        Assert.Throws<InvalidDataException>(() => Route([a], [edge]));
        Assert.Throws<InvalidDataException>(() => Route([a, b], [edge], new CamPathEdit("A", 0, false, [new CamJoint(.21, 3)])));
    }

    [Fact]
    public void GridDeduplicatesOnlyTheRequestedEdgesIncludingAdjacentSpans()
    {
        const int rows = 12, columns = 24;
        var paths = Enumerable.Range(0, rows * columns)
            .Select(i => Rect($"p{i}", i, i % columns * 20, i / columns * 10, 20, 10)).ToArray();
        var edges = CamRouting.FindEdges(paths);
        Assert.Equal((rows - 1) * columns + (columns - 1) * rows, edges.Count);
        var enabled = edges.Where((_, i) => i % 3 != 0).ToArray();
        var moves = Route(paths, enabled);
        CheckContinuity(moves);
        Assert.Equal(enabled.Sum(e => e.Length), moves.Where(m => m.Kind == CamMotion.Shared).Sum(m => m.Length));
        Assert.Equal(paths.Sum(p => p.Length) - enabled.Sum(e => e.Length),
            moves.Where(m => m.Kind != CamMotion.Travel).Sum(m => m.Length));
    }
}
