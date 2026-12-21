using System.Diagnostics;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class RasterNestingCompactionTests
{
    [Theory]
    [InlineData(4.90, false)]
    [InlineData(4.999, false)]
    [InlineData(5, true)]
    public void FiveMillimetreClearanceIsRequiredForContours(double actual, bool valid)
    {
        var sheet = new SheetDefinition(3000, 1219, 30, 5);
        var sr = new SheetResult { Index = 1, Width = sheet.Width, Height = sheet.Height };
        var first = new Placement("Panel", 1, 30, 30, 100, 60, false, ShapeOps.RectShape("Panel", 100, 60));
        var second = first with { X = 130 + actual, Instance = 2 };
        sr.Placements.AddRange([first, second]);
        var result = new NestResult();
        result.Sheets.Add(sr);
        Assert.Equal(valid, Validator.CheckPlacement(sr, 1, second, sheet) == null);
        Assert.Equal(valid, Validator.Check(result, sheet).Count == 0);
    }

    [Fact]
    public void PositiveSpacingRemovesRasterSlackWithoutChangingOrder()
    {
        var sheet = new SheetDefinition(3000, 1219, 30, 5);
        var v = new RasterNester.Variant { W = 302.979699, H = 78.0111 };
        List<RasterNester.Placed> items = [new(0, 1, v, 340, 30), new(0, 2, v, 30, 30), new(0, 3, v, 30, 115)];
        RasterNester.CompactSpacing(items, sheet, default);
        Assert.Equal(30, items[1].X);
        Assert.Equal(30, items[1].Y);
        Assert.Equal(5, items[0].X - items[1].X - v.W, 8);
        Assert.Equal(5, items[2].Y - items[1].Y - v.H, 8);
    }

    [Fact]
    public void ZeroSpacingCompactionRevisitsPartAfterLaterBlockerMoves()
    {
        static RasterNester.Variant Rectangle(string name, double width, double height)
        {
            var shape = ShapeOps.RectShape(name, width, height);
            return new RasterNester.Variant
            {
                Shape = shape,
                Loops = ShapeOps.Build(shape),
                HasContour = true,
                W = width,
                H = height
            };
        }

        var index = new RasterNester.PlacementIndex();
        index.Add(new RasterNester.Placed(0, 1, Rectangle("Earlier blocker", 2060.1, 320), 5, 5));
        index.Add(new RasterNester.Placed(1, 1, Rectangle("Part A", 180.014, 320), 2070, 5));
        index.Add(new RasterNester.Placed(2, 1, Rectangle("Part to compact", 480.014, 1174.014), 2255, 5));
        index.Add(new RasterNester.Placed(3, 1, Rectangle("Later blocker", 2060.1, 320), 5, 325));
        index.Add(new RasterNester.Placed(4, 1, Rectangle("Part B", 180.014, 320), 2070, 325));

        var options = new NestOptions { MaxSeconds = 5 };
        RasterNester.CompactZeroSpacing(index, new SheetDefinition(3000, 1219, 5, 0),
            options, Stopwatch.StartNew(), null);

        var compacted = Assert.Single(index.Items, item => item.V.Shape.Name == "Part to compact");
        var laterBlocker = Assert.Single(index.Items, item => item.V.Shape.Name == "Part B");
        double remainingGap = compacted.X - (laterBlocker.X + laterBlocker.V.W);
        Assert.True(remainingGap is >= 0 and <= 0.001,
            $"expected parts to be adjacent; T15 x={compacted.X:0.###}, B x={laterBlocker.X:0.###}, B width={laterBlocker.V.W:0.###}, gap={remainingGap:0.###}; " +
            string.Join("; ", index.Items.Select(item =>
                $"{item.V.Shape.Name}@{item.X:0.###},{item.Y:0.###} {item.V.W:0.###}x{item.V.H:0.###}")));
    }
}
