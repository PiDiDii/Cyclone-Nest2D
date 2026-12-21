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

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    public void DuplicateGroupStopsAtLowestQuotaAndUndoesTogether(int dx, int dy)
    {
        var vm = new MainViewModel(new FakeDialogs());
        var a = PartItem.NewRect("A", 8, 10, 5);
        var b = PartItem.NewRect("B", 12, 8, 3);
        vm.Parts.Add(a);
        vm.Parts.Add(b);
        Assert.True(vm.TryPlaceManually(a, 200, 200));
        Assert.True(vm.TryPlaceManually(b, 220, 220));
        vm.SetSelectedPlacements([0, 1]);

        Assert.Equal(4, vm.DuplicateSelectedUntilBlocked(dx, dy));
        var placements = vm.SelectedSheet!.Sheet.Placements;
        Assert.Equal(3, a.PlacedQuantity);
        Assert.Equal(0, b.RemainingQuantity);
        Assert.Equal(placements[1].X - placements[0].X, placements[5].X - placements[4].X);
        Assert.Equal(placements[1].Y - placements[0].Y, placements[5].Y - placements[4].Y);
        Assert.Equal(0, vm.DuplicateSelectedUntilBlocked(dx, dy));
        Assert.True(vm.UndoNestingEdit());
        Assert.Equal(1, a.PlacedQuantity);
        Assert.Equal(1, b.PlacedQuantity);
        Assert.True(vm.RedoNestingEdit());
        Assert.Equal(6, vm.SelectedSheet!.Sheet.Placements.Count);
    }

    [Fact]
    public void DuplicateStopsBeforeObstacleOrSheetEdge()
    {
        var vm = new MainViewModel(new FakeDialogs(), new NestSettings { SheetWidth = 100, SheetHeight = 80, Margin = 5, Spacing = 2 });
        var part = PartItem.NewRect("A", 10, 10, 100);
        vm.Parts.Add(part);
        Assert.True(vm.TryPlaceManually(part, 40, 30));
        Assert.True(vm.TryPlaceManually(part, 70, 30));
        vm.SetSelectedPlacements([0]);
        Assert.Equal(1, vm.DuplicateSelectedUntilBlocked(1, 0));
        Assert.Equal(2, vm.DuplicateSelectedUntilBlocked(-1, 0));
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
    [InlineData(2, 122)]
    [InlineData(5, 125)]
    public void ArrowStopsAtTheStepOfTwoSteppedParts(double spacing, double expectedY)
    {
        var points = new (double X, double Y)[] { (0, 0), (220, 0), (220, 105), (150, 105), (150, 100), (0, 100), (0, 0) };
        var edges = points.Zip(points.Skip(1), (a, b) => new LineSeg(a.X, a.Y, b.X, b.Y)).ToArray();
        var shape = new DxfShape("Step", edges, 1, new Dictionary<string, int>(), [], 0);
        var sheet = new SheetResult { Width = 600, Height = 400 };
        var definition = new SheetDefinition(600, 400, 1, spacing);
        var fixedPart = new Placement(shape.Name, 1, 180, 20, 220, 105, false, shape);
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
