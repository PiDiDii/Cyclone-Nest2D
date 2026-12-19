using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class ContourDiagnosticsTests
{
    private static DxfShape Shape(IEnumerable<Seg> segments) =>
        new("plate", segments.ToArray(), 1, new Dictionary<string, int>(), [], 0);

    private static List<Seg> Box(double w = 20) =>
    [
        new LineSeg(0, 0, w, 0), new LineSeg(w, 0, w, 10),
        new LineSeg(w, 10, 0, 10), new LineSeg(0, 10, 0, 0)
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReverseStrokeAtAStepKeepsTheContinuousEdgeRegardlessOfInputOrder(bool strayFirst)
    {
        var stray = new LineSeg(23.9898, 13.9899, 20.0031, 13.9899);
        var continuous = new LineSeg(20.0016, 13.9879, 23.9898, 13.9899);
        List<Seg> cuts =
        [
            new CircleSeg(8, 5, 2),
            new ArcSeg(14, 5, 1, 0, Math.PI), new ArcSeg(14, 5, 1, Math.PI, Math.PI),
            new LineSeg(0, 0, 0, 11), new LineSeg(0, 11, 20.0016, 11),
            new LineSeg(20.0016, 11, 20.0016, 13.9879), continuous,
            new LineSeg(23.9898, 13.9899, 23.9898, 0), new LineSeg(23.9898, 0, 0, 0)
        ];
        var expected = ShapeOps.Build(Shape(cuts));
        cuts.Insert(strayFirst ? 0 : cuts.Count, stray);
        var input = Shape(cuts);
        var result = ShapeOps.InspectDrawing(input);
        Assert.True(result.Reliable, result.Problem);
        Assert.Equal(1, result.OuterContours);
        Assert.Equal(3, result.Loops.Count);
        Assert.Equal(expected.Area, result.Area, 8);
        Assert.False(result.ContainsMaterial(8, 5));
        Assert.False(result.ContainsMaterial(14, 5));
        var point = Assert.Single(result.IssuePoints);
        Assert.Equal(21.99645, point.X, 7);
        Assert.Equal(13.9899, point.Y, 7);
        Assert.Same(stray, Assert.Single(result.DuplicateLines));
        Assert.Contains(input.Segments, seg => ReferenceEquals(seg, continuous));
        Assert.Contains(input.Segments, seg => ReferenceEquals(seg, stray));
        // Neither standard validation nor nesting can silently suppress a stroke.
        Assert.False(ShapeOps.Build(input).Reliable);
    }

    [Fact]
    public void ExactCopyReportsOnlyTheRedundantObject()
    {
        var cuts = Box();
        var copy = new LineSeg(0, 0, 20, 0);
        cuts.Add(copy);
        var result = ShapeOps.InspectDrawing(Shape(cuts));
        Assert.True(result.Reliable);
        Assert.Equal(200, result.Area);
        Assert.Same(copy, Assert.Single(result.DuplicateLines));
        Assert.Equal((10d, 0d), Assert.Single(result.IssuePoints));
    }

    [Theory]
    [InlineData(20, 0, 0.0051, "0")]  // Beyond absolute coincidence limit.
    [InlineData(2, 0, 0.0021, "0")]   // Beyond relative limit.
    [InlineData(20, 0.002, 0.002, "0")] // Parallel with no common end.
    [InlineData(20, 0, 0, "other")]   // Different layer.
    public void SimilarCutsWithoutSufficientEvidenceStayFlagged(double w, double y0, double y1, string layer)
    {
        var cuts = Box(w);
        cuts.Add(new LineSeg(0, y0, w, y1, layer));
        var result = ShapeOps.InspectDrawing(Shape(cuts));
        Assert.False(result.Reliable);
        Assert.Empty(result.DuplicateLines);
        Assert.Contains((0d, 0d), result.IssuePoints);
        Assert.Contains((w, 0d), result.IssuePoints);
    }

    [Fact]
    public void NeitherCandidateMatchesTheAdjacentEdgesAtBothEnds()
    {
        var cuts = Box();
        cuts[0] = new LineSeg(0, 0, 20, 0.003);
        cuts.Add(new LineSeg(0, 0, 20, 0.001));
        var result = ShapeOps.InspectDrawing(Shape(cuts));
        Assert.False(result.Reliable);
        Assert.Empty(result.DuplicateLines);
        Assert.NotEmpty(result.IssuePoints);
    }

    [Fact]
    public void AmbiguousJunctionInsideAnOuterContourCannotBeHiddenByItsBoundingBox()
    {
        var cuts = Box();
        cuts.AddRange([new LineSeg(4, 2, 9, 2), new LineSeg(9, 2, 9, 6), new LineSeg(9, 6, 4, 2),
            new LineSeg(4, 2, 9, 2.01)]);
        var result = ShapeOps.InspectDrawing(Shape(cuts));
        Assert.False(result.Reliable);
        Assert.Empty(result.DuplicateLines);
        Assert.Contains((4d, 2d), result.IssuePoints);
        Assert.Contains((9d, 2d), result.IssuePoints);
        Assert.False(ShapeOps.Build(Shape(cuts)).Reliable);
    }

    [Fact]
    public void DuplicateInsideAnOpenChainDoesNotAuthorizeRemovingAStroke()
    {
        var cuts = Box();
        cuts.AddRange([new LineSeg(2, 6, 5, 6), new LineSeg(5, 6, 10, 6),
            new LineSeg(10, 6, 5, 6), new LineSeg(10, 6, 13, 6)]);
        var result = ShapeOps.InspectDrawing(Shape(cuts));
        Assert.False(result.Reliable);
        Assert.Contains((7.5d, 6d), result.IssuePoints);
    }

    [Fact]
    public void ARealGapReportsItsTwoTipsOnlyAndIsNeverBridged()
    {
        var cuts = Box();
        cuts[0] = new LineSeg(0, 0, 8, 0);
        cuts.Add(new LineSeg(8.021, 0, 20, 0));
        cuts.Add(new CircleSeg(10, 5, 1));
        var result = ShapeOps.InspectDrawing(Shape(cuts));
        Assert.False(result.Reliable);
        Assert.Empty(result.DuplicateLines);
        Assert.Equal(2, result.IssuePoints.Count);
        Assert.Contains((8d, 0d), result.IssuePoints);
        Assert.Contains((8.021, 0d), result.IssuePoints);
    }

    [Fact]
    public void IndependentOuterContoursEachGetALocation()
    {
        var result = ShapeOps.InspectDrawing(Shape([new CircleSeg(5, 5, 5), new CircleSeg(25, 5, 5)]));
        Assert.Equal(2, result.OuterContours);
        Assert.Equal(2, result.IssuePoints.Count);
        Assert.Contains((10d, 5d), result.IssuePoints);
        Assert.Contains((30d, 5d), result.IssuePoints);
    }
}
