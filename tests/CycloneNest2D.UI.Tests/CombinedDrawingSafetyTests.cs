using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CombinedDrawingSafetyTests
{
    private static string Circle(int x, int y, int r) =>
        $"0\nCIRCLE\n8\nCUT\n10\n{x}\n20\n{y}\n40\n{r}\n";

    private static string Label(int x, int y, string name, string qty)
    {
        string label = "";
        foreach (string line in new[] { "VAT LIEU: SS400", $"SO LUONG: {qty}", "DO DAY: 2", $"PART NUMBER: {name}" })
        {
            label += $"0\nTEXT\n8\nINFO\n10\n{x}\n20\n{y}\n40\n2\n1\n{line}\n";
            y -= 3;
        }
        return label;
    }

    private static CombinedDrawing Scan(string entities)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".dxf");
        try
        {
            File.WriteAllText(path, "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n");
            return CombinedDrawing.Read(path);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ShuffledEntitiesMatchKnownNamesQuantitiesOutlinesAndHolesAcrossRows()
    {
        var drawing = Scan(Label(90, 80, "B", "7") + Circle(10, 100, 3) + Circle(17, 20, 6) +
            Label(11, 9, "C", "11") + Circle(100, 100, 10) + Circle(10, 100, 8) + Label(2, 80, "A", "2"));
        Assert.Equal(3, drawing.Groups.Count);
        Assert.Equal(3, drawing.Labels.Count);
        foreach (var (name, qty, radii) in new[] { ("A", 2, new[] { 3d, 8d }), ("B", 7, new[] { 10d }), ("C", 11, new[] { 6d }) })
        {
            var row = Assert.Single(drawing.Labels, l => l.Name == name);
            Assert.True(row.Include, row.Note);
            Assert.True(row.Parse(out var thickness, out var quantity));
            Assert.Equal((2d, qty, "SS400"), (thickness, quantity, row.Material));
            var group = Assert.Single(drawing.Groups, g => g.Id == row.GroupId);
            Assert.Equal(radii, group.Segments.Cast<CircleSeg>().Select(c => c.R).Order());
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2.5")]
    [InlineData("abc")]
    public void BadQuantityNeverDefaultsToOne(string quantity)
    {
        var row = Assert.Single(Scan(Circle(10, 20, 5) + Label(5, 9, "A", quantity)).Labels);
        Assert.False(row.Include);
        Assert.False(row.Parse(out _, out _));
    }

    [Fact]
    public void MergedDrawingMatchesStockRowsAndPreservesInternalCodeSuffixes()
    {
        static string Text(int x, int y, string content) =>
            $"0\nTEXT\n8\nINFO\n10\n{x}\n20\n{y}\n40\n2\n1\n{content}\n";
        var drawing = Scan(Text(0, 62, "DO DAY: 2.5") + Text(0, 59, "VAT LIEU: ZAM") +
            Circle(50, 60, 12) + Text(50, 60, "DEMO A 1 - 02") +
            Circle(100, 60, 10) + Text(100, 60, "DEMO A_1 - 07") +
            Text(0, 22, "DO DAY: 1") + Text(0, 19, "VAT LIEU: SS400") +
            Circle(70, 20, 8) + Text(70, 20, "DEMO B - 03"));
        Assert.Equal(3, drawing.Labels.Count);
        Assert.Equal(3, drawing.Labels.Select(l => l.GroupId).OfType<int>().Distinct().Count());
        foreach (var (name, stock, thickness, quantity, radius) in new[] {
            ("DEMO A 1", "ZAM", 2.5, 2, 12), ("DEMO A_1", "ZAM", 2.5, 7, 10), ("DEMO B", "SS400", 1d, 3, 8) })
        {
            var label = Assert.Single(drawing.Labels, l => l.Name == name);
            Assert.True(label.Parse(out var actualThickness, out var actualQty));
            Assert.Equal((stock, thickness, quantity), (label.Material, actualThickness, actualQty));
            var group = drawing.Groups[label.GroupId!.Value - 1];
            Assert.Equal(radius, Assert.IsType<CircleSeg>(Assert.Single(group.Segments)).R);
            Assert.DoesNotContain(group.Texts, t => t.Content == label.SourceText);
        }
    }

    [Fact]
    public void TwoCandidateLabelsRequireExplicitShapeAssignment()
    {
        var drawing = Scan(Circle(20, 30, 12) + Label(8, 10, "A", "2") + Label(26, 10, "B", "4"));
        Assert.Equal(2, drawing.Labels.Count);
        Assert.All(drawing.Labels, l => { Assert.Null(l.GroupId); Assert.False(l.Include); });
    }

    [Fact]
    public void DuplicatePartNumbersAndUnlabelledGeometryRemainVisibleForReview()
    {
        var drawing = Scan(Circle(10, 20, 5) + Circle(50, 20, 5) + Circle(90, 20, 5) +
            Label(5, 9, "A", "2") + Label(45, 9, "a", "3"));
        Assert.All(drawing.Labels, l => { Assert.False(l.Include); Assert.Contains("Trùng mã", l.Note); });
        Assert.Single(drawing.Groups, g => drawing.Labels.All(l => l.GroupId != g.Id));
    }
}
