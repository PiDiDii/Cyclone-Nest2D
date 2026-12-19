using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class NestingPriorityTests
{
    [Theory]
    [InlineData(NestSearchMode.Fast, false)]
    [InlineData(NestSearchMode.Balanced, false)]
    [InlineData(NestSearchMode.Quality, false)]
    [InlineData(NestSearchMode.Balanced, true)]
    public void SmallerUrgentPartsReserveFirstSheetBeforeLargeParts(NestSearchMode mode, bool portfolio)
    {
        var sheet = new SheetDefinition(100, 100, 2, 2);
        var parts = new[]
        {
            new PartDefinition("Large", 90, 90, 1, Priority: 1),
            new PartDefinition("Normal", 18, 18, 2),
            new PartDefinition("High", 22, 22, 1, Priority: 4),
            new PartDefinition("Urgent", 12, 10, 2, Shape: ShapeOps.RectShape("Urgent", 12, 10), Priority: 5)
        };
        var result = NestEngine.Run(parts, sheet, new NestOptions
        {
            MaxSeconds = 5, TargetUtilizationPercent = 0, SearchMode = mode,
            RotationStep = 45, OrderSearch = OrderExperiments.Both, UsePortfolio = portfolio,
            PrioritySheetLimit = 1
        });

        Assert.Empty(result.Unplaced);
        Assert.Equal(2, result.Sheets.Count);
        Assert.Equal(new[] { "Urgent", "Urgent", "High", "Normal", "Normal" },
            result.Sheets[0].Placements.Select(p => p.PartName));
        Assert.Equal("Large", Assert.Single(result.Sheets[1].Placements).PartName);
        Assert.Empty(Validator.Check(result, sheet));
    }

    [Fact]
    public void EqualPrioritiesKeepNormalOrderingAndUnplaceablePartDoesNotBlockOthers()
    {
        var sheet = new SheetDefinition(100, 100, 2, 2);
        var parts = new[]
        {
            new PartDefinition("Small", 20, 15, 1, Priority: 2),
            new PartDefinition("Large", 90, 90, 1, Priority: 2)
        };
        var options = new NestOptions { SearchMode = NestSearchMode.Fast, MaxSeconds = 2 };
        var normal = NestEngine.Run(parts.Select(p => p with { Priority = 3 }).ToArray(), sheet, options);
        var equal = NestEngine.Run(parts, sheet, options);
        Assert.Equal(normal.Sheets.SelectMany(s => s.Placements), equal.Sheets.SelectMany(s => s.Placements));
        var mixed = NestEngine.Run([.. parts, new PartDefinition("Too big", 120, 120, 1, Priority: 5)], sheet, options);
        Assert.NotEmpty(mixed.Unplaced);
        Assert.Equal(2, mixed.Sheets.Sum(s => s.Placements.Count));
        Assert.Empty(Validator.Check(mixed, sheet));
    }

    [Fact]
    public void AppliedQuantitiesAreComparedAtHighestDifferingLevel()
    {
        Assert.True(NestingPriority.Compare([5], [4, 4, 4]) > 0);
        Assert.True(NestingPriority.Compare([5, 2, 2], [5, 3]) < 0);
        Assert.Equal(0, NestingPriority.Compare([5, 2, 4], [2, 4, 5]));
    }

    [Fact]
    public void LimitedRunReservesRoomForMoreUrgentCopiesThenFillsTheGap()
    {
        var stock = new SheetDefinition(100, 100, 0, 0);
        var result = NestEngine.Run([
            new PartDefinition("Filler", 100, 19, 1, Shape: ShapeOps.RectShape("Filler", 100, 19), Priority: 1),
            new PartDefinition("Large", 80, 95, 1, false, Priority: 5),
            new PartDefinition("Wide", 100, 39, 2, false, Priority: 5)
        ], stock, new NestOptions
        {
            SearchMode = NestSearchMode.Quality, OrderSearch = OrderExperiments.Both,
            PrioritySheetLimit = 1, TargetUtilizationPercent = 85, RotationStep = 45
        });

        Assert.Equal(new[] { "Wide", "Wide", "Filler" }, result.Sheets[0].Placements.Select(p => p.PartName));
        Assert.Equal("Large", Assert.Single(result.Sheets[1].Placements).PartName);
        Assert.Empty(Validator.Check(result, stock));
    }

    [Theory]
    [InlineData(1, NestingStrategyId.RasterDiverse)]
    [InlineData(2, NestingStrategyId.RasterBaseline)]
    public void PortfolioScoresOnlyTheSheetsThatWillBeApplied(int limit, NestingStrategyId expected)
    {
        var selector = new PortfolioSelector([
            new StockTrial(NestingStrategyId.RasterBaseline, limit),
            new StockTrial(NestingStrategyId.RasterDiverse, limit)
        ]);
        var sheet = new SheetDefinition(100, 100, 0, 0);
        var run = new NestingPortfolioRunner(selector).Run([
            new PartDefinition("Normal", 45, 45, 4),
            new PartDefinition("Urgent", 90, 90, 1, Priority: 5)
        ], sheet, new NestOptions
        {
            PrioritySheetLimit = limit,
            Portfolio = new NestPortfolioOptions { HighPartTypeThreshold = 2 }
        });
        Assert.Equal(2, run.Reasons.Count);
        Assert.Equal(expected, run.BestResult.StrategyId);
        Assert.Empty(Validator.Check(run.BestResult.Result, sheet));
    }

    // Identical material and utilization. Only the order in which sheets would be used differs.
    private sealed class StockTrial(NestingStrategyId id, int expectedLimit) : INestingStrategy
    {
        public NestingStrategyId Id => id;
        public string Name => id.ToString();
        public string Description => Name;

        public StrategyRunResult Run(IReadOnlyList<PartDefinition> parts, SheetDefinition sheet,
            NestBudget budget, CancellationToken cancellationToken)
        {
            Assert.Equal(expectedLimit, budget.PrioritySheetLimit);
            var normal = new SheetResult { Width = sheet.Width, Height = sheet.Height };
            for (int i = 0; i < 4; i++)
                normal.Placements.Add(new Placement("Normal", i + 1, i % 2 * 50, i / 2 * 50, 45, 45, false));
            var urgent = new SheetResult { Width = sheet.Width, Height = sheet.Height };
            urgent.Placements.Add(new Placement("Urgent", 1, 0, 0, 90, 90, false));
            var result = new NestResult();
            result.Sheets.AddRange(Id == NestingStrategyId.RasterBaseline ? [normal, urgent] : [urgent, normal]);
            result.Sheets[0].Index = 1;
            result.Sheets[1].Index = 2;
            return new StrategyRunResult(Id, Name, result, Name, 0, true);
        }
    }
}
