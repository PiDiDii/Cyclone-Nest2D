using System.Diagnostics;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class RasterNestingCompactionTests
{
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
