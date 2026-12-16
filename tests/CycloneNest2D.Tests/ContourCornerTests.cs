using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class ContourCornerTests
{
    // L-shaped plate with a square hole. The two lines at (20, 10) run
    // slightly past the corner, as in the T08 profiles in the combined DXF.
    private static DxfShape Plate(double overrun, bool spur = false)
    {
        double endY = 10 - overrun;
        List<Seg> lines =
        [
            new LineSeg(0, 0, 40, 0), new LineSeg(40, 0, 40, 10),
            new LineSeg(40, 10, 19.998, 10), new LineSeg(20, 30, 20, endY),
            new LineSeg(20, 30, 0, 30), new LineSeg(0, 30, 0, 0),
            new LineSeg(4, 4, 8, 4), new LineSeg(8, 4, 8, 8),
            new LineSeg(8, 8, 4, 8), new LineSeg(4, 8, 4, 4)
        ];
        if (spur) lines.Add(new LineSeg(20, endY, 20.02155, endY - 0.0215));
        return new DxfShape("T08", lines, 1, new Dictionary<string, int>(), [], 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CrossingEndsUseActualIntersectionAndPreserveHoleAfterPlacement(bool spur)
    {
        var plate = Plate(0.0215, spur);
        var original = ShapeOps.Build(plate);
        var placed = ShapeOps.Build(plate.Place(100, 150, true), 30, 40);

        foreach (var loops in new[] { original, placed })
        {
            Assert.True(loops.Reliable, loops.Problem);
            Assert.Equal(1, loops.OuterContours);
            Assert.Equal(2, loops.Loops.Count);
            Assert.Equal(40 * 10 + 20 * 20 - 4 * 4, loops.Area, 8);
        }
        Assert.False(original.ContainsMaterial(6, 6));
        Assert.False(original.ContainsMaterial(30, 20));
        Assert.True(original.ContainsMaterial(19.99, 10.01));
        Assert.False(placed.ContainsMaterial(124, 156));
        var outer = Assert.Single(placed.Loops, loop => loop.X.Length > 4);
        Assert.Equal((100d, 130d, 150d, 190d), (outer.X.Min(), outer.X.Max(), outer.Y.Min(), outer.Y.Max()));
    }

    [Theory]
    [InlineData(-0.0215)]
    [InlineData(0.041)]
    public void RealGapOrLongOverrunIsNotAClosedCorner(double overrun)
    {
        Assert.False(ShapeOps.Build(Plate(overrun)).Reliable);
    }

    [Fact]
    public void ShortChamferWithAnotherCutAtItsTipIsNotADanglingStroke()
    {
        var plate = Plate(0.0215, spur: true);
        var cuts = plate.Segments.Append(new LineSeg(20.02155, 9.957, 23, 9.957));
        Assert.False(ShapeOps.Build(cuts, plate.Width, plate.Height).Reliable);
    }

    [Fact]
    public void TwoPossibleCrossingsAtOneEndNeedReview()
    {
        var plate = Plate(0.035);
        var cuts = plate.Segments.Append(new LineSeg(19.969, 9.995, 24, 9.995));
        Assert.False(ShapeOps.Build(cuts, plate.Width, plate.Height).Reliable);
    }
}
