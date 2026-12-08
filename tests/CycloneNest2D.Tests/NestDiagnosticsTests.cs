using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class NestDiagnosticsTests
{
    [Fact]
    public void HeightBandsPreserveHoleParityAtBandBoundaries()
    {
        var perforated = LoopSet.FromRect(64, 64);
        for (int k = 0; k < 40; k++)
        {
            double x = 2 + k % 8 * 7, y = 2 + k / 8 * 12;
            perforated.Loops.Add(([x, x + 4, x + 4, x], [y, y, y + 4, y + 4]));
        }
        perforated.Finish();
        for (int y = -1; y <= 65; y++)
        for (int x = -1; x <= 65; x++)
            Assert.Equal(perforated.ContainsMaterial(x, y + 8, dy: 8), perforated.ContainsMaterial(x, y));
    }

    [Fact]
    public void IndexedSegmentChecksMatchFullScanAcrossARing()
    {
        var shape = new DxfShape("Ring", [new CircleSeg(100, 100, 100, "CUT"), new CircleSeg(100, 100, 65, "CUT")],
            1, new Dictionary<string, int> { ["CUT"] = 1 }, [], 0);
        var indexed = ShapeOps.Build(shape);
        var plain = ShapeOps.Build(shape);
        plain.SegmentBlocks = plain.Loops.Select(_ => Array.Empty<LoopSet.SegmentBounds>()).ToArray();
        var insert = LoopSet.FromRect(16, 12);
        var metrics = new NestDiagnostics();
        foreach (double gap in new[] { 0.0, 1.25, 3.0 })
        for (int x = -20; x <= 210; x += 5)
        for (int y = -10; y <= 210; y += 9)
            Assert.Equal(ShapeOps.Conflict(insert, x, y, plain, -7, 4, gap),
                ShapeOps.Conflict(insert, x, y, indexed, -7, 4, gap, metrics));
        Assert.True(metrics.SkippedSegmentPairs > 0);
    }

    [Fact]
    public void CrossoverRetainsDistinctInstancesAndOrderOfBothParents()
    {
        List<(int, int)> elite = [(1, 1), (1, 2), (2, 1), (3, 1), (3, 2)];
        var other = elite.AsEnumerable().Reverse().ToList();
        Assert.Equal(new[] { (3, 2), (1, 2), (2, 1), (3, 1), (1, 1) },
            RasterNester.CrossOrders(elite, other, 1, 3));
    }

    [Fact]
    public void ConflictDetectsContainmentWithoutTreatingHolesAsMaterial()
    {
        var outer = ShapeOps.Build(ShapeOps.RectShape("Outer", 10, 10));
        var inner = ShapeOps.Build(ShapeOps.RectShape("Inner", 2, 2));
        var ring = new DxfShape(
            "Ring",
            [new CircleSeg(10, 10, 10, "CUT"), new CircleSeg(10, 10, 8, "CUT")],
            1,
            new Dictionary<string, int> { ["CUT"] = 1 },
            Array.Empty<string>(),
            0);
        var holeInsert = ShapeOps.Build(ShapeOps.RectShape("Hole insert", 5, 5));

        Assert.True(ShapeOps.Conflict(outer, 0, 0, inner, 4, 4, 0));
        Assert.False(ShapeOps.Conflict(ShapeOps.Build(ring), 0, 0, holeInsert, 6, 6, 0));
    }

    [Fact]
    public void CollectsVariantSearchAndConflictMetricsWithoutChangingPlacementValidity()
    {
        var ring = new DxfShape(
            "Ring",
            [new CircleSeg(10, 10, 10, "CUT"), new CircleSeg(10, 10, 8, "CUT")],
            1,
            new Dictionary<string, int> { ["CUT"] = 1 },
            Array.Empty<string>(),
            0);
        var insert = ShapeOps.RectShape("Insert", 5, 5);
        var parts = new[]
        {
            new PartDefinition("Ring", ring.Width, ring.Height, 1, true, ring),
            new PartDefinition("Insert", insert.Width, insert.Height, 1, true, insert)
        };
        var sheet = new SheetDefinition(30, 30, 0, 1);
        var diagnostics = new NestDiagnostics();
        var ringLoops = ShapeOps.Build(ring);
        var insertLoops = ShapeOps.Build(insert);

        Assert.False(ShapeOps.Conflict(ringLoops, 0, 0, insertLoops, 6, 6, 0));
        Assert.True(ShapeOps.Conflict(ringLoops, 0, 0, insertLoops, 0, 0, 0));
        Assert.False(ShapeOps.Conflict(ringLoops, 0, 0, insertLoops, 40, 40, 1));

        var result = NestEngine.Run(parts, sheet, new NestOptions
        {
            AllowRotation = false,
            MaxSeconds = 5,
            TargetUtilizationPercent = 0,
            Diagnostics = diagnostics
        });

        Assert.Empty(result.Unplaced);
        Assert.Empty(Validator.Check(result, sheet));
        Assert.True(diagnostics.VariantGeometryMilliseconds > 0);
        Assert.True(diagnostics.VariantRasterizationMilliseconds > 0);
        Assert.True(diagnostics.RasterCellSizeMillimeters > 0);
        Assert.True(diagnostics.PrimaryVariantsBuilt > 0);
        Assert.True(diagnostics.SearchMilliseconds > 0);
        Assert.True(diagnostics.VerifyMilliseconds > 0);
        Assert.True(diagnostics.ConflictCalls > 0);
        Assert.True(diagnostics.ConflictMilliseconds >= 0);
    }

    [Fact]
    public void VerifyXIndexKeepsZeroSpacingPlacementsValid()
    {
        var block = ShapeOps.RectShape("Block", 5, 5);
        var parts = new[]
        {
            new PartDefinition("Block", block.Width, block.Height, 80, false, block)
        };
        var sheet = new SheetDefinition(50, 50, 0, 0);
        var diagnostics = new NestDiagnostics();

        var result = NestEngine.Run(parts, sheet, new NestOptions
        {
            AllowRotation = false,
            MaxSeconds = 5,
            TargetUtilizationPercent = 0,
            Diagnostics = diagnostics
        });

        Assert.Empty(result.Unplaced);
        Assert.Empty(Validator.Check(result, sheet));
        Assert.True(diagnostics.VerifyIndexCulled > 0);
    }

    [Fact]
    public void AdaptiveCellSizeAccountsForPartScaleAndSpacing()
    {
        var part = new PartDefinition("Small", 6, 6, 1, false);
        var sheet = new SheetDefinition(2500, 2500, 0, 3);
        var diagnostics = new NestDiagnostics();

        var result = NestEngine.Run(new[] { part }, sheet, new NestOptions
        {
            AllowRotation = false,
            MaxSeconds = 5,
            TargetUtilizationPercent = 0,
            Diagnostics = diagnostics
        });

        Assert.Empty(result.Unplaced);
        Assert.Empty(Validator.Check(result, sheet));
        Assert.True(diagnostics.RasterCellSizeMillimeters < 2);
        Assert.True(diagnostics.RasterCellSizeMillimeters >= 2 / Math.Sqrt(1.25) - 1e-9);
    }

    [Fact]
    public void LastSheetStripFitsBesideTriangleAt45Degrees()
    {
        var triangle = new DxfShape("Triangle",
            [new LineSeg(0, 0, 98, 0, "CUT"), new LineSeg(98, 0, 0, 98, "CUT"),
             new LineSeg(0, 98, 0, 0, "CUT")], 1, new Dictionary<string, int> { ["CUT"] = 1 }, [], 0);
        var strip = ShapeOps.RectShape("Strip", 98, 10);
        var parts = new[] { new PartDefinition("Triangle", 98, 98, 1, false, triangle),
                            new PartDefinition("Strip", 98, 10, 1, true, strip) };
        var sheet = new SheetDefinition(100, 100, 0, 1);

        var primary = NestEngine.Run(parts, sheet, new NestOptions { RotationStep = 90 });
        var fine = NestEngine.Run(parts, sheet, new NestOptions { RotationStep = 45 });

        Assert.Equal(2, primary.Sheets.Count);
        var placements = Assert.Single(fine.Sheets).Placements;
        Assert.Equal(2, placements.Count);
        Assert.Equal(45, Assert.Single(placements, p => p.PartName == "Strip").AngleDeg % 90);
        Assert.Empty(fine.Unplaced);
        Assert.Empty(Validator.Check(fine, sheet));
    }

    [Fact]
    public void BalancedRotatesMissingTypesAndSkipsCompletedTypesOnEarlierSheets()
    {
        var parts = new[] {
            new PartDefinition("Block", 65, 65, 1, true, ShapeOps.RectShape("Block", 65, 65)),
            new PartDefinition("Square", 60, 60, 1, true, ShapeOps.RectShape("Square", 60, 60)),
            new PartDefinition("Diagonal", 110, 4, 1, true, ShapeOps.RectShape("Diagonal", 110, 4))
        };
        var sheet = new SheetDefinition(100, 100, 0, 1);
        var balanced = new NestDiagnostics();
        var quality = new NestDiagnostics();
        foreach (var (mode, diagnostics) in new[] { (NestSearchMode.Balanced, balanced), (NestSearchMode.Quality, quality) })
        {
            var result = NestEngine.Run(parts, sheet, new NestOptions
                { RotationStep = 45, TargetUtilizationPercent = 0, SearchMode = mode, Diagnostics = diagnostics });
            Assert.Empty(result.Unplaced);
            Assert.Empty(Validator.Check(result, sheet));
            Assert.Equal(parts.Select(p => p.Name).Order(), result.Sheets.SelectMany(s => s.Placements).Select(p => p.PartName).Order());
        }
        Assert.True(balanced.FineVariantsBuilt < quality.FineVariantsBuilt);
    }

    [Fact]
    public void CancellationAfterPrimaryLayoutKeepsItsPlacements()
    {
        using var cancel = new CancellationTokenSource();
        var diagnostics = new NestDiagnostics();
        var part = new PartDefinition("Square", 65, 65, 2, true, ShapeOps.RectShape("Square", 65, 65));
        var sheet = new SheetDefinition(100, 100, 0, 1);
        var result = NestEngine.Run([part], sheet, new NestOptions {
            RotationStep = 45, TargetUtilizationPercent = 0, Cancel = cancel.Token,
            Diagnostics = diagnostics, Report = _ => cancel.Cancel()
        });

        Assert.True(cancel.IsCancellationRequested);
        Assert.Equal(0, diagnostics.FineVariantsBuilt);
        Assert.Empty(result.Unplaced);
        Assert.Equal(new[] { 1, 2 }, result.Sheets.SelectMany(s => s.Placements).Select(p => p.Instance).Order());
        Assert.Empty(Validator.Check(result, sheet));
    }

    [Fact]
    public void FineRotationVariantsAreDeferredUntilTargetIsNotMet()
    {
        var shape = ShapeOps.RectShape("Contour", 10, 20);
        var part = new PartDefinition("Contour", shape.Width, shape.Height, 1, true, shape);
        var sheet = new SheetDefinition(50, 50, 0, 0);
        var targetDiagnostics = new NestDiagnostics();
        var targetResult = NestEngine.Run(new[] { part }, sheet, new NestOptions
        {
            AllowRotation = true,
            RotationStep = 45,
            MaxSeconds = 5,
            TargetUtilizationPercent = 1,
            Diagnostics = targetDiagnostics
        });

        Assert.Empty(targetResult.Unplaced);
        Assert.Empty(Validator.Check(targetResult, sheet));
        Assert.Equal(0, targetDiagnostics.FineVariantsBuilt);

        var exhaustiveDiagnostics = new NestDiagnostics();
        var exhaustiveResult = NestEngine.Run(new[] { part }, sheet, new NestOptions
        {
            AllowRotation = true,
            RotationStep = 45,
            MaxSeconds = 5,
            TargetUtilizationPercent = 0,
            Diagnostics = exhaustiveDiagnostics
        });

        Assert.Empty(exhaustiveResult.Unplaced);
        Assert.Empty(Validator.Check(exhaustiveResult, sheet));
        Assert.True(exhaustiveDiagnostics.PrimaryVariantsBuilt > 0);
        Assert.True(exhaustiveDiagnostics.FineVariantsBuilt > 0);
    }
}
