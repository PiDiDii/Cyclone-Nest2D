using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

[Trait("Domain", "ManualPlacement")]
public sealed class ManualEditCacheTests
{
    private static readonly SheetDefinition Stock = new(300, 200, 5, 1);

    private static DxfShape Plate(double markY = 24)
    {
        var cut = ShapeOps.RectShape("plate", 80, 40).Place(10, 20, false)
            .Append(new CircleSeg(30, 30, 8)).ToArray();
        return new DxfShape("plate", cut, 1, new Dictionary<string, int>(), [], 0,
            markSegments: [new LineSeg(14, markY, 22, markY, "Mark")]);
    }

    private static SheetResult Sheet(Placement placement)
    {
        var sheet = new SheetResult { Index = 1, Width = Stock.Width, Height = Stock.Height };
        sheet.Placements.Add(placement);
        return sheet;
    }

    [Fact]
    public void TranslationReusesMaterialAndUpdatesMarkHitTestAndSpacingInsideHole()
    {
        var plate = new Placement("plate", 1, 50, 70, 80, 40, false, Plate());
        var sheet = Sheet(plate);
        var first = PreviewBuilder.Build(sheet, Stock);
        Assert.Equal(-1, first.HitTest(70, 80));
        Assert.Equal(0, first.HitTest(62, 90));
        var chip = new Placement("chip", 1, 68, 78, 4, 4, false);
        Assert.Null(Validator.CheckPlacement(sheet, -1, chip, Stock));
        Assert.NotNull(Validator.CheckPlacement(sheet, -1, chip with { X = 74 }, Stock));

        var moved = sheet.Placements[0] = PlacementOps.Moved(plate, 61, 75);
        Assert.Same(PlacementOutline.For(plate), PlacementOutline.For(moved));
        var next = PreviewBuilder.Build(sheet, Stock);
        Assert.Equal(0, next.HitTest(70, 80));
        Assert.Equal(-1, next.HitTest(81, 85));
        Assert.Equal(new LineSeg(65, 79, 73, 79, "Mark"), Assert.Single(next.Parts[0].Marks));
        Assert.NotNull(Validator.CheckPlacement(sheet, -1, chip, Stock));
        Assert.Null(Validator.CheckPlacement(sheet, -1, chip with { X = 79, Y = 83 }, Stock));
        Assert.Equal(-1, first.HitTest(70, 80));
    }

    [Fact]
    public void RotationMirrorAndLegacyOrientationDoNotReuseAnOldHole()
    {
        var plate = new Placement("plate", 1, 50, 70, 80, 40, false, Plate());
        var material = PlacementOutline.For(plate);
        Assert.False(material.ContainsMaterial(20, 10));
        var legacy = plate with { Rotated = true, Width = 40, Height = 80 };
        var rotated = PlacementOps.Rotated90(plate);
        var flipped = PlacementOps.Mirrored(plate, 90, 90);
        foreach (var part in new[] { rotated, legacy })
        {
            var outline = PlacementOutline.For(part);
            Assert.NotSame(material, outline);
            Assert.False(outline.ContainsMaterial(30, 20));
            Assert.True(outline.ContainsMaterial(20, 10));
            var scene = PreviewBuilder.Build(Sheet(part), Stock);
            Assert.Equal(-1, scene.HitTest(part.X + 30, part.Y + 20));
            Assert.Equal(0, scene.HitTest(part.X + 20, part.Y + 10));
        }
        Assert.False(PlacementOutline.For(flipped).ContainsMaterial(60, 10));
        Assert.True(PlacementOutline.For(flipped).ContainsMaterial(20, 10));
        Assert.False(PlacementOutline.For(plate with { Width = 100 }).Reliable);
        Assert.True(PlacementOutline.For(plate).Reliable);
    }

    [Fact]
    public void UnchangedPreviewReusesOnlyTheSameIndexAndErrorState()
    {
        var plate = new Placement("plate", 1, 50, 70, 80, 40, false, Plate());
        var sheet = Sheet(plate);
        sheet.Placements.Add(plate with { X = 140, Instance = 2 });
        var original = PreviewBuilder.Build(sheet, Stock);
        var warning = PreviewBuilder.Build(sheet, Stock, new Dictionary<int, string> { [0] = "Overlap" });
        Assert.Same(original.Parts[1], warning.Parts[1]);
        Assert.Equal("Overlap", warning.Parts[0].InvalidReason);
        Assert.Null(original.Parts[0].InvalidReason);
        Assert.Null(PreviewBuilder.Build(sheet, Stock).Parts[0].InvalidReason);
        sheet.Placements.RemoveAt(0);
        var remaining = Assert.Single(PreviewBuilder.Build(sheet, Stock).Parts);
        Assert.Equal(0, remaining.Index);
        Assert.Equal(140, remaining.X);
        Assert.Equal("plate #2", remaining.Label);
    }

    [Fact]
    public void PatternSignatureTracksMachiningAndIsIndependentOfCallerOwnedLists()
    {
        var source = Plate();
        var cuts = source.Segments.ToList();
        var marks = source.MarkSegments.ToList();
        var shape = new DxfShape("plate", cuts, 1, source.Layers, [], 0, markSegments: marks);
        var p = new Placement("plate", 1, 50, 70, 80, 40, false, shape);
        var first = Sheet(p);
        var second = Sheet(p with { Instance = 2, Shape = Plate() });
        var items = new[] { new SheetItem(first), new SheetItem(second) };
        Assert.Equal(2, Assert.Single(NestingPatternGrouping.Group(items)).Quantity);
        cuts.Clear();
        marks.Clear();
        Assert.False(PlacementOutline.For(p).ContainsMaterial(20, 10));
        Assert.Single(shape.MarkSegments);
        second.Placements[0] = p with { Shape = Plate(markY: 26) };
        Assert.Equal(2, NestingPatternGrouping.Group(items).Count);
        second.Placements[0] = PlacementOps.Mirrored(p, 90, 90);
        Assert.Equal(2, NestingPatternGrouping.Group(items).Count);
        second.Placements[0] = p;
        Assert.Equal(2, Assert.Single(NestingPatternGrouping.Group(items)).Quantity);
    }

    private static (MainViewModel Model, PartItem Part) ManualLayout()
    {
        var settings = new NestSettings { SheetWidth = 300, SheetHeight = 200, Margin = 5, Spacing = 1 };
        var preset = new SheetPreset("SS400", 300, 200, "SS400", 2);
        settings.SheetPresets.Clear();
        settings.SheetPresets.Add(preset);
        var model = new MainViewModel(new FakeDialogs(), settings);
        var part = PartItem.NewRect("block", 40, 20, 2);
        part.AssignPreset(preset);
        model.Parts.Add(part);
        Assert.True(model.TryPlaceManually(part, 50, 60));
        return (model, part);
    }

    [Fact]
    public void UniqueSheetKeepsThumbnailButMergeSplitAndHistoryRegroupTheSheets()
    {
        var (model, part) = ManualLayout();
        Assert.True(model.AddManualSheet());
        Assert.True(model.TryPlaceManually(part, 52, 60));
        model.SetSelectedPlacements([0]);
        var pattern = model.SelectedNestingPattern!;
        int revision = pattern.Revision;
        var changes = new List<string?>();
        pattern.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.True(model.TryMoveSelected(-1, 0));
        Assert.Same(pattern, model.SelectedNestingPattern);
        Assert.True(pattern.Revision > revision);
        Assert.Contains(nameof(pattern.Revision), changes);
        Assert.Equal(2, model.SelectedSheetGroupCount);
        Assert.True(model.TryMoveSelected(-1, 0));
        Assert.Equal(1, model.SelectedSheetGroupCount);
        Assert.Equal(2, model.SelectedNestingPattern!.Quantity);
        Assert.True(model.TryDropSelected(20, 0));
        Assert.Equal(2, model.SelectedSheetGroupCount);
        Assert.True(model.UndoNestingEdit());
        Assert.Equal(1, model.SelectedSheetGroupCount);
        Assert.Equal(30, model.Scene.Parts[0].X);
        Assert.True(model.RedoNestingEdit());
        Assert.Equal(2, model.SelectedSheetGroupCount);
        Assert.Equal(50, model.Scene.Parts[0].X);
        Assert.Equal(0, Assert.Single(model.SelectedPlacementIndices));
    }

    [Fact]
    public void InvalidRotationAndItsUndoRedoUpdateBothWarningsAndExportValidation()
    {
        var (model, part) = ManualLayout();
        Assert.True(model.TryPlaceManually(part, 50, 85));
        model.SetSelectedPlacements([0]);
        Assert.Empty(model.GetExportValidationErrors());
        model.RotateSelected();
        Assert.All(model.Scene.Parts, part => Assert.NotNull(part.InvalidReason));
        Assert.NotEmpty(model.GetExportValidationErrors());
        Assert.True(model.UndoNestingEdit());
        Assert.All(model.Scene.Parts, part => Assert.Null(part.InvalidReason));
        Assert.Empty(model.GetExportValidationErrors());
        Assert.True(model.RedoNestingEdit());
        Assert.All(model.Scene.Parts, part => Assert.NotNull(part.InvalidReason));
        Assert.NotEmpty(model.GetExportValidationErrors());
        Assert.False(model.TryDropSelected(0, 1));
        Assert.True(model.TryDropSelected(0, -10));
        Assert.All(model.Scene.Parts, part => Assert.Null(part.InvalidReason));
        Assert.Empty(model.GetExportValidationErrors());
    }
}
