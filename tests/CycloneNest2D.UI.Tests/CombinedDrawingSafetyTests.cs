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
            label += $"0\nTEXT\n8\nDXF_INFO\n10\n{x}\n20\n{y}\n40\n2\n1\n{line}\n";
            y -= 3;
        }
        return label;
    }

    private static string MarkText(int x, int y, string code) =>
        $"0\nTEXT\n8\nTEXT_MARK\n10\n{x}\n20\n{y}\n40\n2\n1\n{code}\n";

    private static CombinedDrawing Scan(string entities, short infoColor = 3, short markColor = 1)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".dxf");
        try
        {
            const string tables = "0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n70\n2\n";
            string layers =
                $"0\nLAYER\n2\nDXF_INFO\n70\n0\n62\n{infoColor}\n6\nCONTINUOUS\n" +
                $"0\nLAYER\n2\nTEXT_MARK\n70\n0\n62\n{markColor}\n6\nCONTINUOUS\n";
            File.WriteAllText(path, tables + layers + "0\nENDTAB\n0\nENDSEC\n" +
                "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n");
            return CombinedDrawing.Read(path);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ShuffledEntitiesMatchKnownNamesQuantitiesOutlinesAndHolesAcrossRows()
    {
        var drawing = Scan(Label(90, 80, "B", "7") + Circle(10, 100, 3) + Circle(17, 20, 6) +
            Label(11, 9, "C", "11") + Circle(100, 100, 10) + Circle(10, 100, 8) + Label(2, 80, "A", "2") +
            MarkText(100, 100, "B") + MarkText(17, 20, "C") + MarkText(16, 100, "A"));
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
        var row = Assert.Single(Scan(Circle(10, 20, 5) + Label(5, 9, "A", quantity) + MarkText(10, 20, "A")).Labels);
        Assert.False(row.Include);
        Assert.False(row.Parse(out _, out _));
    }

    [Fact]
    public void MergedDrawingMatchesStockRowsAndPreservesInternalCodeSuffixes()
    {
        static string Text(int x, int y, string content) =>
            $"0\nTEXT\n8\nDXF_INFO\n10\n{x}\n20\n{y}\n40\n2\n1\n{content}\n";
        var drawing = Scan(Text(0, 62, "DO DAY: 2.5") + Text(0, 59, "VAT LIEU: ZAM") +
            Circle(50, 60, 12) + Text(50, 60, "DEMO A 1 - 02") +
            Circle(100, 60, 10) + Text(100, 60, "DEMO A_1 - 07") +
            Text(0, 22, "DO DAY: 1") + Text(0, 19, "VAT LIEU: SS400") +
            Circle(70, 20, 8) + Text(70, 20, "DEMO B - 03") +
            MarkText(50, 60, "DEMO A 1") + MarkText(100, 60, "DEMO A_1") + MarkText(70, 20, "DEMO B"));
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
        Assert.All(drawing.Labels, label => Assert.NotEmpty(label.Name));
    }

    [Fact]
    public void MetadataFieldsWithRightAlignedInsertionOffsetsStayTogether()
    {
        static string Text(int x, int y, string content) =>
            $"0\nTEXT\n8\nDXF_INFO\n10\n{x}\n20\n{y}\n40\n10\n1\n{content}\n";

        var drawing = Scan(Circle(100, 100, 10) +
            Text(100, 80, "DO DAY: 2.5") +
            Text(100, 55, "SO LUONG: 3") +
            Text(73, 30, "VAT LIEU: ZAM") +
            Text(55, 5, "PART NUMBER: LV5.1_T40") + MarkText(100, 100, "LV5.1_T40"));

        var label = Assert.Single(drawing.Labels);
        Assert.True(label.Include, label.Note);
        Assert.Equal("LV5.1_T40", label.Name);
        Assert.Equal("ZAM", label.Material);
        Assert.True(label.Parse(out var thickness, out var quantity));
        Assert.Equal(2.5, thickness);
        Assert.Equal(3, quantity);
        Assert.Equal(1, label.GroupId);
    }

    [Fact]
    public void NearbyMetadataLabelsStaySeparateAndDoNotMergeRepeatedHeaderFields()
    {
        static string Text(int x, int y, string content) =>
            $"0\nTEXT\n8\nDXF_INFO\n10\n{x}\n20\n{y}\n40\n10\n1\n{content}\n";
        static string LabelAt(int x, string name, string thickness) =>
            Text(x, 80, $"DO DAY: {thickness}") +
            Text(x, 55, "SO LUONG: 2") +
            Text(x, 30, "VAT LIEU: ZAM") +
            Text(x, 5, $"PART NUMBER: {name}");

        var drawing = Scan(Circle(100, 100, 8) + Circle(140, 100, 8) +
            LabelAt(100, "A", "1.5") + LabelAt(140, "B", "2") +
            MarkText(100, 100, "A") + MarkText(140, 100, "B"));

        Assert.Equal(2, drawing.Labels.Count);
        foreach (var (name, thickness, groupId) in new[] { ("A", "1.5", 1), ("B", "2", 2) })
        {
            var label = Assert.Single(drawing.Labels, l => l.Name == name);
            Assert.True(label.Include, label.Note);
            Assert.Equal(thickness, label.Thickness);
            Assert.Equal(groupId, label.GroupId);
        }
    }

    [Fact]
    public void OpenAuxiliaryCutLinesDoNotBlockAnOtherwiseReliablePart()
    {
        const string openLine = "0\nLINE\n8\nCUT\n10\n15\n20\n15\n11\n18\n21\n18\n";
        var drawing = Scan(Circle(20, 20, 10) + openLine + Label(20, 5, "A", "2") + MarkText(20, 20, "A"));

        var label = Assert.Single(drawing.Labels);
        Assert.True(label.Include, label.Note);
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var items = new CycloneNest2D.UI.PartManagementService().ExtractDrawing(
                drawing, Path.Combine(root, "parts.nest2d"), new CycloneNest2D.UI.NestSettings());
            var item = Assert.Single(items);
            Assert.True(item.IsValid);
            Assert.Equal("A", item.Name);
            Assert.Equal(2, item.Quantity);
            Assert.Equal("A", Assert.Single(item.Geometry!.MarkTexts).Content);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void MetadataLabelMatchesItsRowWhenASeparateHeaderIsCloserToTheShape()
    {
        static string Text(int x, int y, string content) =>
            $"0\nTEXT\n8\nDXF_INFO\n10\n{x}\n20\n{y}\n40\n10\n1\n{content}\n";
        var drawing = Scan(Circle(100, 100, 40) +
            Text(0, 55, "DO DAY: 2") +
            Label(100, 30, "A", "2") + MarkText(100, 100, "A"));

        var label = Assert.Single(drawing.Labels, l => l.Name == "A");
        Assert.True(label.Include, label.Note);
        Assert.Equal(1, label.GroupId);
    }

    [Fact]
    public void StockHeaderWithoutInlinePartCodesIsNotShownAsAnImportablePart()
    {
        static string Text(int x, int y, string content) =>
            $"0\nTEXT\n8\nDXF_INFO\n10\n{x}\n20\n{y}\n40\n10\n1\n{content}\n";
        var drawing = Scan(Circle(100, 100, 10) +
            Text(0, 100, "DO DAY: 3") +
            Text(0, 75, "VAT LIEU: ZAM") +
            Text(100, 80, "DO DAY: 1.5") +
            Text(100, 55, "SO LUONG: 2") +
            Text(100, 30, "VAT LIEU: ZAM") +
            Text(100, 5, "PART NUMBER: A") +
            MarkText(100, 100, "A"));

        var label = Assert.Single(drawing.Labels);
        Assert.True(label.Include, label.Note);
        Assert.Equal(("A", "1.5", "2", "ZAM"), (label.Name, label.Thickness, label.Quantity, label.Material));
        Assert.Equal(1, label.GroupId);
    }

    [Fact]
    public void MissingOrOutsideMarkTextOnlyWarnsAndCanStillBeImported()
    {
        var missingDrawing = Scan(Circle(20, 20, 10) + Label(20, 5, "A", "2"));
        var missing = Assert.Single(missingDrawing.Labels);
        Assert.True(missing.Include);
        Assert.False(missing.HasBlockingIssue);
        Assert.True(missing.HasWarning);
        Assert.Contains("Thiếu mã khắc", missing.Note);

        var outside = Assert.Single(Scan(Circle(20, 20, 10) + Label(20, 5, "A", "2") +
            MarkText(20, 40, "A")).Labels);
        Assert.True(outside.Include);
        Assert.Contains("ngoài biên dạng", outside.Note);

        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var item = Assert.Single(new CycloneNest2D.UI.PartManagementService().ExtractDrawing(
                missingDrawing, Path.Combine(root, "missing.nest2d"), new CycloneNest2D.UI.NestSettings()));
            Assert.True(item.IsValid);
            Assert.Empty(item.Geometry!.MarkTexts);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void MismatchedOrNonRedMarkTextOnlyWarnsAndCanStillBeImported()
    {
        var mismatchedDrawing = Scan(Circle(20, 20, 10) + Label(20, 5, "A", "2") +
            MarkText(20, 20, "B"));
        var mismatched = Assert.Single(mismatchedDrawing.Labels);
        Assert.True(mismatched.Include);
        Assert.False(mismatched.HasBlockingIssue);
        Assert.True(mismatched.HasWarning);
        Assert.Contains("không khớp", mismatched.Note);

        var nonRed = Assert.Single(Scan(Circle(20, 20, 10) + Label(20, 5, "A", "2") +
            MarkText(20, 20, "A"), markColor: 3).Labels);
        Assert.True(nonRed.Include);
        Assert.Contains("màu đỏ", nonRed.Note);

        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var item = Assert.Single(new CycloneNest2D.UI.PartManagementService().ExtractDrawing(
                mismatchedDrawing, Path.Combine(root, "mismatched.nest2d"), new CycloneNest2D.UI.NestSettings()));
            Assert.True(item.IsValid);
            Assert.Equal("B", Assert.Single(item.Geometry!.MarkTexts).Content);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void DuplicateMatchingMarkTextBlocksPartImport()
    {
        var row = Assert.Single(Scan(Circle(20, 20, 10) + Label(20, 5, "A", "2") +
            MarkText(20, 20, "A") + MarkText(22, 20, "A")).Labels);
        Assert.True(row.Include);
        Assert.Contains("nhiều mã khắc", row.Note);
    }

    [Fact]
    public void OpenBranchAttachedToClosedContourDoesNotInvalidateTheContour()
    {
        var geometry = new DxfShape("A",
            [
                new LineSeg(0, 0, 20, 0),
                new LineSeg(20, 0, 20, 10),
                new LineSeg(20, 10, 0, 10),
                new LineSeg(0, 10, 0, 0),
                new LineSeg(0, 0, 2, 2)
            ],
            1, new Dictionary<string, int>(), [], 0);

        var loops = ShapeOps.Build(geometry);

        Assert.True(loops.Reliable, loops.Problem);
        Assert.Equal(1, loops.OuterContours);
        Assert.Equal(1, loops.OpenChains);
    }

    [Fact]
    public void NonGreenDxfInfoIsNotScannedAsPartLabels()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            Scan(Circle(20, 20, 10) + Label(20, 5, "A", "2") + MarkText(20, 20, "A"), infoColor: 1));
        Assert.Contains("DXF_INFO màu xanh lá", ex.Message);
    }

    [Fact]
    public void TwoCandidateLabelsRequireExplicitShapeAssignment()
    {
        var drawing = Scan(Circle(20, 30, 12) + Label(8, 10, "A", "2") + Label(26, 10, "B", "4"));
        Assert.Equal(2, drawing.Labels.Count);
        Assert.All(drawing.Labels, l => { Assert.Null(l.GroupId); Assert.False(l.Include); });
    }

    [Fact]
    public void MetadataLabelChoosesNearestVerticallyAlignedShape()
    {
        var drawing = Scan(Circle(20, 60, 10) + Circle(20, 20, 10) + Label(20, 5, "LOWER", "2"));

        var label = Assert.Single(drawing.Labels);
        Assert.True(label.Include, label.Note);
        Assert.Equal(2, label.GroupId);
        Assert.Equal(10, drawing.Groups[label.GroupId!.Value - 1].Bounds.MinY);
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
