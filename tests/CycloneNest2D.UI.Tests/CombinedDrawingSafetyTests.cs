using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CombinedDrawingSafetyTests
{
    private static string Circle(int x, int y, int r) =>
        $"0\nCIRCLE\n8\nCUT\n10\n{x}\n20\n{y}\n40\n{r}\n";

    private static string InfoText(int x, int y, string content) =>
        $"0\nTEXT\n8\nDXF_INFO\n10\n{x}\n20\n{y}\n40\n2\n1\n{content}\n";

    private static string Label(int x, int y, string name, string qty)
    {
        string label = "";
        foreach (string line in new[] { "VAT LIEU: SS400", $"SO LUONG: {qty}", "DO DAY: 2", $"PART NUMBER: {name}" })
        {
            label += InfoText(x, y, line);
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
        var drawing = Scan(InfoText(0, 62, "DO DAY: 2.5") + InfoText(0, 59, "VAT LIEU: ZAM") +
            Circle(50, 60, 12) + InfoText(50, 60, "DEMO A 1 - 02") +
            Circle(100, 60, 10) + InfoText(100, 60, "DEMO A_1 - 07") +
            InfoText(0, 22, "DO DAY: 1") + InfoText(0, 19, "VAT LIEU: SS400") +
            Circle(70, 20, 8) + InfoText(70, 20, "DEMO B - 03") +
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
    public void TwoLineHeaderOverlappingAShortTopRowCanDescribeTheDrawing()
    {
        // Its midpoint (97) lies below the short top row (98..102).
        var drawing = Scan(InfoText(0, 100, "DO DAY: 2") + InfoText(0, 94, "VAT LIEU: ZAM") +
            Circle(60, 100, 2) + InfoText(60, 100, "A - 02") +
            Circle(60, 60, 3) + InfoText(60, 60, "B - 04"));
        Assert.Empty(drawing.Warnings);
        Assert.Equal(2, drawing.Labels.Count);
        Assert.All(drawing.Labels, row =>
        {
            Assert.True(row.Include, row.Note);
            Assert.False(row.HasLabelIssue);
            Assert.Equal(("ZAM", "2"), (row.Material, row.Thickness));
        });
    }

    [Theory]
    [InlineData(100, 94)] // Each line overlaps a different row.
    [InlineData(120, 115)] // The complete heading is far above the drawing.
    public void UnresolvedHeadingDoesNotGuessStockForAnyRow(int first, int second)
    {
        var drawing = Scan(InfoText(0, first, "DO DAY: 2") + InfoText(0, second, "VAT LIEU: ZAM") +
            Circle(60, 100, 2) + InfoText(60, 100, "A - 02") +
            Circle(60, 94, 2) + InfoText(60, 94, "B - 04"));
        Assert.NotEmpty(drawing.Warnings);
        Assert.All(drawing.Labels, row =>
        {
            Assert.False(row.Include);
            Assert.True(row.HasLabelIssue);
            Assert.Contains("Thiếu vật liệu", row.Note);
            Assert.Contains("Thiếu độ dày", row.Note);
        });
    }

    [Fact]
    public void InlineCodeWithoutStockCanBeReviewedAtItsAnchorAndFixedWithoutChangingSelection()
    {
        var drawing = Scan(Circle(50, 60, 8) + InfoText(53, 61, "A - 01"));
        var row = Assert.Single(drawing.Labels);
        Assert.Equal((53d, 61d), (row.X, row.Y));
        Assert.True(row.HasSourceLabel && row.HasLabelIssue && row.HasBlockingIssue);
        Assert.False(row.Include);
        row.Material = "ZAM";
        row.Thickness = "1,5";
        row.Quantity = "0";
        drawing.Revalidate();
        Assert.Contains("Số lượng", row.Note);
        Assert.DoesNotContain("vật liệu", row.Note);
        row.Quantity = "5";
        drawing.Revalidate();
        Assert.False(row.NeedsReview);
        Assert.False(row.HasLabelIssue);
        Assert.False(row.Include);
        row.Include = true;
        drawing.Revalidate();
        Assert.True(row.Include);
    }

    [Fact]
    public void DuplicateLineIsRemovedOnlyFromTheSplitCopyAndStillHasALocalWarning()
    {
        const string rectangle = "0\nLWPOLYLINE\n8\nCUT\n90\n4\n70\n1\n10\n1000\n20\n100\n10\n1060\n20\n100\n10\n1060\n20\n120\n10\n1000\n20\n120\n";
        const string duplicate = "0\nLINE\n8\nCUT\n10\n1060\n20\n100\n11\n1000\n21\n100.0025\n";
        var drawing = Scan(rectangle + duplicate + Circle(1010, 110, 3) +
            MarkText(1020, 110, "A") + Label(1010, 90, "A", "1"));
        var group = Assert.Single(drawing.Groups);
        var row = Assert.Single(drawing.Labels);
        Assert.True(row.Include, row.Note);
        Assert.True(row.HasWarning);
        Assert.False(row.HasBlockingIssue || row.HasLabelIssue);
        Assert.Contains("trùng", row.Note);
        var point = Assert.Single(group.IssuePoints);
        Assert.Equal(30, point.X, 6);
        Assert.Equal(0.00125, point.Y, 6);
        Assert.Equal(4, group.Segments.OfType<LineSeg>().Count());
        Assert.Single(group.Segments.OfType<CircleSeg>());
        var root = Directory.CreateTempSubdirectory("nest_duplicate_");
        try
        {
            var items = new PartManagementService().ExtractDrawing(drawing,
                Path.Combine(root.FullName, "parts.nest2d"), new NestSettings());
            var part = Assert.Single(items);
            Assert.True(part.IsValid, part.Error);
            Assert.Equal(4, part.Geometry!.Segments.OfType<LineSeg>().Count());
            Assert.Equal(2, ShapeOps.Build(part.Geometry).Loops.Count);
            Assert.Equal("A", Assert.Single(part.Geometry.MarkTexts).Content);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void RealGapStaysBlockedAndEndpointsAreNotMistakenForLabelErrors()
    {
        const string open = "0\nLWPOLYLINE\n8\nCUT\n90\n6\n70\n0\n10\n16\n20\n20\n10\n10\n20\n20\n10\n10\n20\n30\n10\n30\n20\n30\n10\n30\n20\n20\n10\n17\n20\n20\n";
        var drawing = Scan(open + Label(20, 15, "A", "1"));
        var row = Assert.Single(drawing.Labels);
        Assert.False(row.Include);
        Assert.True(row.HasBlockingIssue);
        Assert.False(row.HasLabelIssue);
        var group = Assert.Single(drawing.Groups);
        Assert.Contains((6d, 0d), group.IssuePoints);
        Assert.Contains((7d, 0d), group.IssuePoints);
        row.Material = "ZAM";
        drawing.Revalidate();
        Assert.True(row.HasBlockingIssue);
    }

    [Fact]
    public void SingleStockHeaderAppliesToInlinePartsAcrossSeparateRows()
    {
        var drawing = Scan(InfoText(0, 102, "DO DAY: 1.5") + InfoText(0, 99, "VAT LIEU: SS400") +
            Circle(50, 100, 12) + InfoText(50, 100, "APF5.1 T40 - 01") +
            Circle(70, 60, 10) + InfoText(70, 60, "APF5.2 T45  1 - 02") +
            Circle(50, 20, 8) + InfoText(50, 20, "LV5_T08  - 04"));

        Assert.Empty(drawing.Warnings);
        Assert.Equal(3, drawing.Labels.Count);
        foreach (var (name, id, qty) in new[] { ("APF5.1 T40", 1, 1), ("APF5.2 T45  1", 2, 2), ("LV5_T08", 3, 4) })
        {
            var row = Assert.Single(drawing.Labels, l => l.Name == name);
            Assert.True(row.Include, row.Note);
            Assert.False(row.NeedsReview);
            Assert.Equal(id, row.GroupId);
            Assert.True(row.Parse(out var thickness, out var quantity));
            Assert.Equal(("SS400", 1.5, qty), (row.Material, thickness, quantity));
            Assert.Empty(drawing.Groups[id - 1].Texts);
        }
    }

    [Theory]
    [InlineData(60, false)] // Two competing headers beside the first row.
    [InlineData(20, true)]  // Each header belongs to a different row.
    public void MultipleStockHeadersNeverSupplyAnUnmatchedRow(int secondY, bool firstRowsResolved)
    {
        var drawing = Scan(InfoText(0, 62, "DO DAY: 1.5") + InfoText(0, 59, "VAT LIEU: SS400") +
            InfoText(20, secondY + 2, "DO DAY: 2") + InfoText(20, secondY - 1, "VAT LIEU: ZAM") +
            Circle(50, 60, 8) + InfoText(50, 60, "A - 01") +
            Circle(50, 20, 8) + InfoText(50, 20, "B - 02") +
            Circle(50, -20, 8) + InfoText(50, -20, "C - 03"));

        Assert.Equal(firstRowsResolved, Assert.Single(drawing.Labels, l => l.Name == "A").Include);
        Assert.Equal(firstRowsResolved, Assert.Single(drawing.Labels, l => l.Name == "B").Include);
        var unmatched = Assert.Single(drawing.Labels, l => l.Name == "C");
        Assert.Equal(3, unmatched.GroupId);
        Assert.Empty(unmatched.Material);
        Assert.Empty(unmatched.Thickness);
        Assert.True(unmatched.HasBlockingIssue);
        Assert.False(unmatched.Include);
    }

    [Fact]
    public void IncompleteSecondHeaderDoesNotInheritFirstStock()
    {
        var drawing = Scan(InfoText(0, 62, "DO DAY: 1.5") + InfoText(0, 59, "VAT LIEU: SS400") +
            Circle(50, 60, 8) + InfoText(50, 60, "A - 01") +
            InfoText(0, 22, "VAT LIEU: ZAM") + Circle(50, 20, 8) + InfoText(50, 20, "B - 02"));

        Assert.True(Assert.Single(drawing.Labels, l => l.Name == "A").Include);
        var row = Assert.Single(drawing.Labels, l => l.Name == "B");
        Assert.False(row.Include);
        Assert.Empty(row.Thickness);
        Assert.NotEqual("SS400", row.Material);
    }

    [Fact]
    public void InlinePartLabelOutsideContourStillWarns()
    {
        var drawing = Scan(InfoText(0, 22, "DO DAY: 1.5") + InfoText(0, 19, "VAT LIEU: SS400") +
            Circle(20, 20, 10) + InfoText(29, 29, "A - 02"));

        var row = Assert.Single(drawing.Labels);
        Assert.True(row.Include, row.Note);
        Assert.True(row.HasWarning);
        Assert.Contains("Nhãn nằm ngoài biên dạng", row.Note);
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

    public static TheoryData<string, short, string[]> MarkCases => new()
    {
        { "", 1, [] },
        { MarkText(20, 40, "A"), 1, [] },
        { MarkText(29, 29, "A"), 1, ["A"] },
        { MarkText(20, 20, "B"), 1, ["B"] },
        { MarkText(20, 20, "A"), 3, ["A"] },
        { MarkText(20, 20, "A") + MarkText(22, 20, "A"), 1, ["A", "A"] }
    };

    [Theory]
    [MemberData(nameof(MarkCases))]
    public void MarkTextIsOptionalAndInBoundsAttachmentsSurviveImport(string marks, short color, string[] expected)
    {
        var drawing = Scan(Circle(20, 20, 10) + Circle(20, 20, 3) + Label(20, 5, "A", "2") + marks, markColor: color);
        var row = Assert.Single(drawing.Labels);
        Assert.True(row.Include, row.Note);
        Assert.False(row.HasBlockingIssue);
        Assert.False(row.HasWarning);
        Assert.Empty(row.Note);
        Assert.Empty(drawing.Warnings);

        var root = Directory.CreateTempSubdirectory();
        try
        {
            var item = Assert.Single(new CycloneNest2D.UI.PartManagementService().ExtractDrawing(
                drawing, Path.Combine(root.FullName, "parts.nest2d"), new CycloneNest2D.UI.NestSettings()));
            Assert.True(item.IsValid);
            Assert.Equal("A", item.Name);
            Assert.Equal(expected, item.Geometry!.MarkTexts.Select(t => t.Content));
            Assert.DoesNotContain("biên dạng trong", item.TextInfo);
            Assert.DoesNotContain(item.Warnings, warning => warning.Contains("biên dạng trong"));
        }
        finally { root.Delete(true); }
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
