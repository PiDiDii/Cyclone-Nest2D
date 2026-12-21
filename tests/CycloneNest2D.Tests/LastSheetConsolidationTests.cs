using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class LastSheetConsolidationTests
{
    [Fact]
    public void FitsAtFractionalClearanceAndKeepsExistingPlacement()
    {
        var sheet = new SheetDefinition(100, 50, 1, 1.25);
        var parts = new[] { new PartDefinition("Panel", 48.375, 48, 2, false) };
        var original = StopBeforeConsolidation(parts, sheet);
        var result = NestEngine.Run(parts, sheet, Options());

        Assert.Equal(2, original.Sheets.Count);
        Assert.Empty(Validator.Check(original, sheet));
        var packed = Assert.Single(result.Sheets);
        Assert.Equal(original.Sheets[0].Placements[0], packed.Placements[0]);
        Assert.Equal(new[] { 1, 2 }, packed.Placements.Select(p => p.Instance));
        Assert.Equal(1.25, packed.Placements[1].X - packed.Placements[0].X - packed.Placements[0].Width, 6);
        Assert.Empty(result.Unplaced);
        Assert.Empty(Validator.Check(result, sheet));
    }

    [Fact]
    public void DiscardsPartialMovesWhenOnlyOneOfTwoCopiesFits()
    {
        var sheet = new SheetDefinition(100, 50, 0, 1.25);
        var bracket = Bracket(1);
        var insert = new PartDefinition("Insert", 48.625, 20, 1, false);
        var one = NestEngine.Run([bracket, insert], sheet, Options());
        Assert.Single(one.Sheets);
        Assert.Empty(Validator.Check(one, sheet));

        var parts = new[] { bracket, insert with { Quantity = 2 } };
        var original = StopBeforeConsolidation(parts, sheet);
        var result = NestEngine.Run(parts, sheet, Options());
        Assert.Equal(new[] { 1, 2 }, result.Sheets.Select(s => s.Placements.Count));
        static IEnumerable<(int, string, int, double, double, double)> Layout(NestResult layout) =>
            layout.Sheets.SelectMany(s => s.Placements.Select(p => (s.Index, p.PartName, p.Instance, p.X, p.Y, p.AngleDeg)));
        // The cancelled run skips final compaction. Only the second insert moves.
        var expected = Layout(original).ToArray();
        expected[2].Item5 = insert.Height + sheet.Spacing;
        Assert.Equal(expected, Layout(result));
        Assert.Empty(result.Unplaced);
        Assert.Empty(Validator.Check(result, sheet));
    }

    [Fact]
    public void DistributesLastSheetAcrossTwoReceiversWithoutMovingTheirParts()
    {
        var sheet = new SheetDefinition(100, 50, 0, 1.25);
        var parts = new[] { Bracket(2), new PartDefinition("Insert", 48.625, 20, 2, false) };
        var original = StopBeforeConsolidation(parts, sheet);
        Assert.Equal(new[] { 1, 1, 2 }, original.Sheets.Select(s => s.Placements.Count));

        var result = NestEngine.Run(parts, sheet, Options());
        Assert.Equal(2, result.Sheets.Count);
        for (int i = 0; i < result.Sheets.Count; i++)
        {
            var resident = original.Sheets[i].Placements[0];
            var current = Assert.Single(result.Sheets[i].Placements, p => p.PartName == "Bracket");
            Assert.Equal((resident.Instance, resident.X, resident.Y, resident.AngleDeg),
                         (current.Instance, current.X, current.Y, current.AngleDeg));
            Assert.Single(result.Sheets[i].Placements, p => p.PartName == "Insert");
        }
        Assert.Equal(new[] { 1, 2 }, result.Sheets.SelectMany(s => s.Placements)
            .Where(p => p.PartName == "Insert").Select(p => p.Instance).Order());
        Assert.Empty(result.Unplaced);
        Assert.Empty(Validator.Check(result, sheet));
    }

    private static PartDefinition Bracket(int quantity)
    {
        var points = new (double X, double Y)[] {
            (0, 0), (50.125, 0), (50.125, 16), (100, 16), (100, 18), (50.125, 18), (50.125, 50), (0, 50)
        };
        var outline = points.Zip(points.Skip(1).Append(points[0]),
            (a, b) => (Seg)new LineSeg(a.X, a.Y, b.X, b.Y, "CUT")).ToList();
        var shape = new DxfShape("Bracket", outline, 1, new Dictionary<string, int> { ["CUT"] = 1 }, [], 0);
        return new PartDefinition("Bracket", 100, 50, quantity, false, shape);
    }

    private static NestOptions Options() => new() { SearchMode = NestSearchMode.Fast, TargetUtilizationPercent = 0 };

    private static NestResult StopBeforeConsolidation(PartDefinition[] parts, SheetDefinition sheet)
    {
        using var cancel = new CancellationTokenSource();
        var options = Options();
        options.Cancel = cancel.Token;
        options.Report = message =>
        {
            if (message.Contains("thử dồn", StringComparison.Ordinal)) cancel.Cancel();
        };
        var result = NestEngine.Run(parts, sheet, options);
        Assert.True(cancel.IsCancellationRequested);
        Assert.Empty(result.Unplaced);
        return result;
    }
}
