using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

[Trait("Domain", "ManualPlacement")]
public sealed class ArrowPlacementTests
{
    private readonly ManualPlacementService service = new();

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    public void BothArrowModesRespectAnObstacleBetweenSteps(int dx, int dy)
    {
        var sheet = new SheetResult { Width = 20, Height = 20 };
        var definition = new SheetDefinition(20, 20, 0, 0);
        var shape = ShapeOps.RectShape("A", .1, .1);
        var part = new Placement("A", 1, 10, 10, .1, .1, false, shape);
        var obstacle = part with { Instance = 2, X = 10 + dx * .45, Y = 10 + dy * .45 };
        var companion = part with { Instance = 3, X = 10 + dy, Y = 10 + dx };
        sheet.Placements.AddRange([part, obstacle, companion]);
        int[] group = [0, 2];

        Assert.False(service.TryMoveSelected(sheet, definition, group, dx, dy));
        Assert.Equal(part, sheet.Placements[0]);
        Assert.True(service.MoveSelectedUntilBlocked(sheet, definition, group, dx, dy));
        Assert.Equal(10 + dx * .35, sheet.Placements[0].X, 5);
        Assert.Equal(10 + dy * .35, sheet.Placements[0].Y, 5);
        Assert.Equal(companion.X + dx * .35, sheet.Placements[2].X, 5);
        Assert.Equal(companion.Y + dy * .35, sheet.Placements[2].Y, 5);
        Assert.Equal(obstacle, sheet.Placements[1]);
        Assert.False(service.MoveSelectedUntilBlocked(sheet, definition, group, dx, dy));
        Assert.True(service.TryMoveSelected(sheet, definition, group, -dx, -dy));
    }

    [Fact]
    public void AlignedEdgesMayTouchButMustNotShareMaterial()
    {
        var contour = LoopSet.FromRect(20, 10);
        Assert.False(ShapeOps.Conflict(contour, 0, 0, contour, 0, 10, 0));
        Assert.True(ShapeOps.Conflict(contour, 0, 0, contour, 0, 9.9, 0));
    }

    [Fact]
    public void ArrowsInsideAHoleStopAtItsInnerContour()
    {
        var segments = ShapeOps.RectShape("plate", 40, 40).Segments
            .Concat(ShapeOps.RectShape("hole", 10, 10).Place(15, 15, false)).ToArray();
        var plate = new DxfShape("Plate", segments, 1, new Dictionary<string, int>(), [], 0);
        var sheet = new SheetResult { Width = 80, Height = 80 };
        var definition = new SheetDefinition(80, 80, 0, 0);
        sheet.Placements.Add(new Placement("Plate", 1, 10, 10, 40, 40, false, plate));
        sheet.Placements.Add(new Placement("Chip", 1, 28, 28, 2, 2, false));
        Assert.True(service.TryMoveSelected(sheet, definition, [1], 1, 0));
        Assert.True(service.MoveSelectedUntilBlocked(sheet, definition, [1], 1, 0));
        Assert.Equal(33, sheet.Placements[1].X, 5);
        Assert.Null(Validator.CheckPlacement(sheet, 1, sheet.Placements[1], definition));
    }

    [Theory]
    [InlineData(0, 120)]
    [InlineData(2, 121.9)]
    public void ArrowStopsAtTheStepOfTwoRealCapParts(double spacing, double expectedY)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "CycloneNest2D.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var part = DxfReader.Read(Path.Combine(root.FullName, "dxf test", "T2.5_Q8_ZAM_CAP2.1_T01_Default_Flat-Pattern1.dxf"));
        var sheet = new SheetResult { Width = 600, Height = 400 };
        var definition = new SheetDefinition(600, 400, 1, spacing);
        var fixedPart = new Placement(part.Name, 1, 180, 20, part.Width, part.Height, false, part.Geometry);
        sheet.Placements.AddRange([fixedPart, fixedPart with { Instance = 2, X = 65, Y = 170 }]);

        Assert.True(service.MoveSelectedUntilBlocked(sheet, definition, [1], 0, -1));
        // At this lateral offset the first material contact is the 100 mm ledge,
        // not the highest point of the 105 mm bounding box.
        Assert.Equal(expectedY, sheet.Placements[1].Y, 5);
        Assert.False(service.TryMoveSelected(sheet, definition, [1], 0, -1));
        Assert.Equal(fixedPart, sheet.Placements[0]);
        var result = new NestResult();
        result.Sheets.Add(sheet);
        Assert.Empty(Validator.Check(result, definition));
    }
}
