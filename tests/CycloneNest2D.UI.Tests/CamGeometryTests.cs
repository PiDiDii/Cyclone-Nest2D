using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamGeometryTests
{
    private static SheetResult Sheet(params Placement[] placements)
    {
        var sheet = new SheetResult { Width = 300, Height = 200 };
        sheet.Placements.AddRange(placements);
        return sheet;
    }

    private static DxfShape Shape(IReadOnlyList<Seg> cut, params Seg[] marks) =>
        new("DXF", cut, 1, new Dictionary<string, int>(), [], 0, markSegments: marks);

    private static DxfShape Bracket() => Shape([
        new LineSeg(10, 20, 50, 20), new LineSeg(50, 20, 50, 30),
        new LineSeg(50, 30, 30, 30), new LineSeg(30, 30, 30, 40),
        new LineSeg(30, 40, 10, 40), new LineSeg(10, 40, 10, 20), new CircleSeg(15, 25, 2)
    ], new LineSeg(12, 22, 18, 22, "Attach"));

    [Theory]
    [InlineData(false, 58, 55, 61)]
    [InlineData(true, 88, 91, 85)]
    public void CutAndMarkUseSameOriginAndRotation(bool bakedMirror, double holeY, double firstY, double lastY)
    {
        var shape = Bracket();
        if (bakedMirror) shape = ShapeOps.Rotate(ShapeOps.MirrorHorizontal(shape), 90);
        var part = new Placement("L", 4, 27, 53, 20, 40, !bakedMirror, shape, bakedMirror ? 90 : 0);
        var sheet = Sheet(part);
        var paths = CamGeometry.Build(sheet);
        Assert.Equal([CamPathKind.Mark, CamPathKind.Hole, CamPathKind.Outer], paths.Select(p => p.Kind));
        Assert.Equal([(45d, firstY), (45d, lastY)], paths[0].Points);
        Assert.False(paths[0].IsClosed);
        Assert.Equal(6, paths[0].Length);
        Assert.All(paths[1].Points, point =>
            Assert.Equal(2, double.Hypot(point.X - 42, point.Y - holeY), 9));
        Assert.True(paths[1].IsClosed);
        Assert.True(paths[2].IsClosed);
        Assert.Equal(6, paths[2].Points.Count);
        Assert.Contains((37, 73), paths[2].Points);
        Assert.Equal(120, paths[2].Length);
        Assert.All(paths, p => Assert.NotEqual(p.Points[0], p.Points[^1]));
        Assert.Same(part, Assert.Single(sheet.Placements));
    }

    [Fact]
    public void NestedIslandAndHoleUseEvenOddRuleRegardlessOfWinding()
    {
        var shape = Shape([.. ShapeOps.RectShape("A", 60, 60).Segments,
            new CircleSeg(30, 30, 15), new CircleSeg(30, 30, 5)]);
        var paths = CamGeometry.Build(Sheet(new Placement("A", 1, 8, 4, 60, 60, false, shape)));
        var hole = Assert.Single(paths, p => p.Kind == CamPathKind.Hole);
        Assert.Equal((53, 34), hole.Points[0]);
        Assert.Contains(paths, p => p.Kind == CamPathKind.Outer && p.Points[0] == (43, 34));
        Assert.Contains(paths, p => p.Kind == CamPathKind.Outer && p.Length == 240);
    }

    [Fact]
    public void ArcAndCircularMarksRespectSignedSweepAndTrueCutOutline()
    {
        var shape = Shape([new ArcSeg(20, 0, 20, 0, Math.PI), new LineSeg(0, 0, 40, 0)],
            new ArcSeg(20, 10, 3, Math.PI / 2, -Math.PI / 2), new CircleSeg(15, 8, 2));
        var paths = CamGeometry.Build(Sheet(new Placement("D", 1, 7, 9, 40, 20, false, shape)));
        Assert.False(paths[0].IsClosed);
        Assert.Equal((27, 22), paths[0].Points[0]);
        Assert.Equal((30, 19), paths[0].Points[^1]);
        Assert.True(paths[1].IsClosed);
        Assert.NotEqual(paths[1].Points[0], paths[1].Points[^1]);
        Assert.Equal((24, 17), paths[1].Points[0]);
        Assert.Equal(CamPathKind.Outer, paths[2].Kind);
        Assert.True(paths[2].IsClosed);
        Assert.InRange(paths[2].Length, 102.7, 102.84);
    }

    [Fact]
    public void PathIdsAndOrderSurviveInstanceRenumberingAndPlacementReordering()
    {
        var a = new Placement("L", 1, 50, 3, 40, 20, false, Bracket());
        var b = a with { X = 3, Instance = 2 };
        var first = CamGeometry.Build(Sheet(a, b));
        var next = CamGeometry.Build(Sheet(b with { Instance = 8 }, a with { Instance = 7 }));
        Assert.Equal(6, first.Select(p => p.Id).Distinct().Count());
        Assert.Equal([CamPathKind.Mark, CamPathKind.Mark, CamPathKind.Hole, CamPathKind.Hole,
                      CamPathKind.Outer, CamPathKind.Outer], first.Select(p => p.Kind));
        Assert.Equal(first.Select(p => p.Id), next.Select(p => p.Id));
        foreach (var (left, right) in first.Zip(next))
        {
            Assert.Equal(left.Points, right.Points);
            Assert.NotEqual(left.PartIndex, right.PartIndex);
            Assert.NotEqual(left.PartLabel, right.PartLabel);
        }
    }

    [Fact]
    public void SameBoundsAndPartNameStillMatchByActualContour()
    {
        // Complementary triangles share a diagonal and have identical bounding boxes.
        var triangle = Shape([new LineSeg(0, 0, 40, 0), new LineSeg(40, 0, 0, 40), new LineSeg(0, 40, 0, 0)]);
        var left = new Placement("A", 1, 5, 7, 40, 40, false, triangle);
        var right = left with { Instance = 2, Shape = ShapeOps.Rotate(triangle, 180) };
        var first = CamGeometry.Build(Sheet(left, right));
        var next = CamGeometry.Build(Sheet(right, left));
        Assert.Equal(2, first.Count);
        foreach (var path in first)
            Assert.Equal(path.Points, Assert.Single(next, p => p.Id == path.Id).Points);
    }

    [Fact]
    public void StartAndProjectionMeasureByLengthIncludingTheClosingEdge()
    {
        var path = Assert.Single(CamGeometry.Build(Sheet(new Placement("R", 1, 10, 20, 40, 10, false))));
        Assert.Equal(100, path.Length);
        Assert.Equal((50, 25), CamGeometry.PointAt(path, .45));
        Assert.Equal((10, 20), CamGeometry.PointAt(path, 1));
        var projected = CamGeometry.Project(path, 7, 25);
        Assert.Equal(.95, projected.Fraction, 10);
        Assert.Equal(3, projected.Distance, 10);
        Assert.Equal((10, 25), CamGeometry.PointAt(path, projected.Fraction));
        var mark = new CamPath("M", 0, "R", CamPathKind.Mark, [(0, 0), (4, 0), (4, 3)], false);
        Assert.Equal((4, 3), CamGeometry.PointAt(mark, 1));
        Assert.Equal(1.5, CamGeometry.Project(mark, 2, 1.5).Distance);
        Assert.Throws<ArgumentOutOfRangeException>(() => CamGeometry.PointAt(path, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => CamGeometry.Project(path, double.PositiveInfinity, 0));
    }

    [Fact]
    public void InvalidOrOpenDxfNeverBecomesARectangle()
    {
        var edges = ShapeOps.RectShape("A", 40, 20).Segments;
        DxfShape[] invalid =
        [
            Shape(edges.Take(3).ToArray()),
            Shape([.. edges, new LineSeg(5, 5, 12, 5)]),
            Shape([.. edges, new CircleSeg(5, 5, -2)]),
            Shape(edges, new LineSeg(3, 4, 3, 4)),
            Shape(edges, new ArcSeg(5, 5, 3, 0, double.NaN))
        ];
        foreach (var shape in invalid)
        {
            var sheet = Sheet(new Placement("A", 7, 0, 0, 40, 20, false, shape));
            var error = Assert.Throws<InvalidDataException>(() => CamGeometry.Build(sheet));
            Assert.Contains("A #7", error.Message);
        }
        Assert.Throws<InvalidDataException>(() => CamGeometry.Build(new SheetResult { Width = 300, Height = 0 }));
        Assert.Throws<InvalidDataException>(() => CamGeometry.Build(
            Sheet(new Placement("A", 1, double.NaN, 0, 40, 20, false))));
    }
}
