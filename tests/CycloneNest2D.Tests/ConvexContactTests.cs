using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class ConvexContactTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContourContactsFindClearSpaceInsideConcavityOrOffCentreCircularHole(bool hole)
    {
        var obstacle = hole ? ShapeOps.Build(new DxfShape("frame",
            [new LineSeg(0,0,100,0), new LineSeg(100,0,100,80), new LineSeg(100,80,0,80),
             new LineSeg(0,80,0,0), new CircleSeg(68,49,18,"0")], 1, new Dictionary<string,int> { ["0"] = 1 }, [], 0))
            : Polygon([(0,0),(100,0),(100,20),(35,20),(35,65),(100,65),(100,80),(0,80)]);
        var insert = LoopSet.FromRect(8, 6);
        Assert.Contains(ConvexContact.AlongContour(obstacle, insert, 2), p =>
            p.X > 35 && p.X + 8 < 100 && p.Y > 20 && p.Y + 6 < 65 &&
            !ShapeOps.Conflict(insert, p.X, p.Y, obstacle, 0, 0, 2 - 1e-8));
    }

    [Theory]
    [InlineData(false, true, 1)]
    [InlineData(true, true, 2)]
    [InlineData(false, false, 2)]
    public void OffGridHoleAcceptsInsertOnlyIfAllowedAndClear(bool island, bool allowHole, int sheets)
    {
        var lines = new List<Seg>();
        void Rectangle(double lo, double hi)
        {
            lines.AddRange([new LineSeg(lo,lo,hi,lo), new LineSeg(hi,lo,hi,hi),
                new LineSeg(hi,hi,lo,hi), new LineSeg(lo,hi,lo,lo)]);
        }
        Rectangle(0, 50);
        Rectangle(13.25, 35.75);
        if (island) Rectangle(24, 25);
        var frame = new DxfShape("frame", lines, 1, new Dictionary<string,int> { ["0"] = 1 }, [], 0);
        var sheet = new SheetDefinition(50, 50, 0, 1.25);
        var result = NestEngine.Run([new PartDefinition("frame", 50, 50, 1, false, frame),
            new PartDefinition("insert", 20, 20, 1, false)], sheet,
            new NestOptions { SearchMode = NestSearchMode.Quality, TargetUtilizationPercent = 0, AllowPartInHole = allowHole });
        Assert.Empty(result.Unplaced);
        Assert.Equal(sheets, result.Sheets.Count);
        Assert.Equal(4 * (island ? 3 : 2), result.Sheets.SelectMany(item => item.Placements)
            .Single(placement => placement.PartName == "frame").Shape!.Segments.Count);
        Assert.Empty(Validator.Check(result, sheet));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SlopingContactAccountsForTranslationClearanceAndWinding(bool reverse)
    {
        var vertices = new (double X, double Y)[] { (0, 0), (10, 0), (0, 10) };
        if (reverse) Array.Reverse(vertices);
        var triangle = Polygon(vertices);
        var square = LoopSet.FromRect(2, 2);
        var bounds = new Rect(3, 5, 8, 8);
        double gap = Math.Sqrt(2);
        var candidates = ConvexContact.OnSheetEdges(triangle, 3, 5, square, bounds, gap);
        Assert.Contains(candidates, p => Math.Abs(p.X - 11) < 1e-8 && Math.Abs(p.Y - 9) < 1e-8);
        Assert.False(ShapeOps.Conflict(triangle, 3, 5, square, 11, 9, gap - 1e-8));
        Assert.True(ShapeOps.Conflict(triangle, 3, 5, square, 11, 8.9, gap - 1e-8));
    }

    [Fact]
    public void FindsNarrowOffGridGapBetweenTwoSlopingObstacles()
    {
        var left = Polygon([(0, 0), (50, 0), (0, 50)]);
        var right = Polygon([(0, 0), (50, 0), (50, 50)]);
        var insert = LoopSet.FromRect(39, 30);
        const double rightX = 52.55, gap = 1.25;
        var bounds = new Rect(0, 0, 102.55 - 39, 50 - 30);
        bool Fits(double x, double y) => !ShapeOps.Conflict(left, 0, 0, insert, x, y, gap - 1e-8) &&
            !ShapeOps.Conflict(right, rightX, 0, insert, x, y, gap - 1e-8);

        Assert.False(Fits(31, 20));
        Assert.False(Fits(32, 20));
        Assert.Contains(ConvexContact.OnSheetEdges(left, 0, 0, insert, bounds, gap),
            p => p.X > 31 && p.X < 32 && p.Y == 20 && Fits(p.X, p.Y));
    }

    [Fact]
    public void TwoSlopesLocateAnInteriorPositionAtClearanceFromBothParts()
    {
        var left = Polygon([(0, 0), (50, 0), (0, 50)]);
        var right = Polygon([(0, 0), (50, 0), (50, 50)]);
        var insert = LoopSet.FromRect(39, 30);
        const double gap = 1.25, rightX = 52.55;
        double expectedX = (50 + rightX - 39) / 2;
        double expectedY = 50 + gap * Math.Sqrt(2) - expectedX;
        var hits = from a in ConvexContact.Supports(left, 0, 0, insert, gap)
                   from b in ConvexContact.Supports(right, rightX, 0, insert, gap)
                   select (a, b);
        Assert.Contains(hits, pair => pair.a.Intersects(pair.b, out double x, out double y) &&
            Math.Abs(x - expectedX) < 1e-8 && Math.Abs(y - expectedY) < 1e-8 &&
            !ShapeOps.Conflict(left, 0, 0, insert, x, y, gap - 1e-8) &&
            !ShapeOps.Conflict(right, rightX, 0, insert, x, y, gap - 1e-8));
        var horizontal = new ConvexContact.Support(0, 1, 10);
        Assert.False(horizontal.Intersects(new(0, -1, 20), out _, out _));
    }

    [Fact]
    public void ConcavePartsUseExistingPlacementSearch()
    {
        var concave = Polygon([(0, 0), (10, 0), (10, 3), (3, 3), (3, 10), (0, 10)]);
        Assert.True(concave.Reliable);
        Assert.Empty(ConvexContact.OnSheetEdges(concave, 0, 0, LoopSet.FromRect(2, 2), new Rect(0, 0, 20, 20), 1));
    }

    private static LoopSet Polygon((double X, double Y)[] vertices)
    {
        var outline = vertices.Zip(vertices.Skip(1).Append(vertices[0]),
            (a, b) => (Seg)new LineSeg(a.X, a.Y, b.X, b.Y, "CUT")).ToList();
        return ShapeOps.Build(new DxfShape("Polygon", outline, 1, new Dictionary<string, int> { ["CUT"] = 1 }, [], 0));
    }
}
