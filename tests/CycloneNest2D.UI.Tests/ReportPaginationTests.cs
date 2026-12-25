using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

[Trait("Domain", "Report")]
public sealed class ReportPaginationTests
{
    private static ReportSheetInfo Sheet(int count, double width = 2500, double height = 1000) =>
        new(count, new SheetDefinition(width, height, 5, 3));

    [Fact]
    public void CurrentPageCanBeAContinuationWithItsOriginalFooter()
    {
        var pages = ReportPagination.Build([Sheet(200), Sheet(1)], landscape: true, twoPerPage: true);
        var current = Assert.Single(ReportPagination.SelectRange(pages, 2, 2));
        Assert.Same(pages[1], current);
        Assert.Equal(2, current.Number);
        Assert.Equal(pages.Count, current.PageCount);
        Assert.Equal(1, Assert.Single(current.Reports).PartPageIndex);
    }

    [Fact]
    public void InclusivePrintRangeUsesPreviewPagesRatherThanSheetNumbers()
    {
        var pages = ReportPagination.Build(Enumerable.Repeat(Sheet(3), 8).ToArray(), landscape: true, twoPerPage: true);
        var selected = ReportPagination.SelectRange(pages, 2, 3);
        Assert.Equal(new[] { 2, 3 }, selected.Select(page => page.Number));
        Assert.Equal(new[] { 2, 3, 4, 5 }, selected.SelectMany(page => page.Reports).Select(slice => slice.SheetIndex));
        Assert.Equal(pages, ReportPagination.SelectRange(pages, 1, 4));
        Assert.Same(pages[^1], Assert.Single(ReportPagination.SelectRange(pages, 4, 4)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 3)]
    public void InvalidPrintRangeDoesNotFallBackToPrintingAll(int from, int to)
    {
        var pages = ReportPagination.Build([Sheet(1), Sheet(1)], landscape: false, twoPerPage: false);
        Assert.Throws<ArgumentException>(() => ReportPagination.SelectRange(pages, from, to));
    }

    [Fact]
    public void ZoomReusesThePageUntilAHoleCrossesTheVisibilityThreshold()
    {
        var screen = new ReportPreviewDetail(1.5);
        Assert.True(screen.CanReuse(10));
        Assert.True(screen.ShowHole(2));
        Assert.True(screen.ShowHole(1));
        Assert.False(screen.ShowHole(.5));
        Assert.False(screen.ShowHole(.25));
        Assert.False(screen.CanReuse(1.49));
        Assert.True(screen.CanReuse(1.5));
        Assert.True(screen.CanReuse(2.99));
        Assert.False(screen.CanReuse(3));
        Assert.True(new ReportPreviewDetail(3).ShowHole(.5));
    }

    [Fact]
    public void EmptyReportHasNoPagesButAnEmptySheetStillHasADiagram()
    {
        Assert.Empty(ReportPagination.Build([], landscape: true, twoPerPage: false));
        var page = Assert.Single(ReportPagination.Build([Sheet(0)], landscape: true, twoPerPage: true));
        var slice = Assert.Single(page.Reports);
        Assert.Equal(0, slice.RowCount);
        Assert.True(slice.DiagramHeight > 0);
    }

    [Theory]
    [InlineData(true, 15, 27)]
    [InlineData(false, 15, 27)]
    [InlineData(true, 27, 15)]
    [InlineData(false, 27, 15)]
    public void BothDiagramsAndAllCodesFitOnOnePage(bool landscape, int first, int second)
    {
        var page = Assert.Single(ReportPagination.Build([Sheet(first), Sheet(second)], landscape, true));
        Assert.Equal(new[] { first, second }, page.Reports.Select(s => s.RowCount));
        Assert.All(page.Reports, s => Assert.True(s.DiagramHeight > 0 && s.PartPageIndex == 0));
        if (landscape) Assert.Equal(2, page.Reports.Single(s => s.RowCount == 27).Columns);
        else Assert.True(page.Reports.MaxBy(s => s.RowCount)!.SlotHeight > page.Reports.MinBy(s => s.RowCount)!.SlotHeight);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreferFullSheetsOverDetachedTablesAndResumePairing(bool landscape)
    {
        var pages = ReportPagination.Build([Sheet(48), Sheet(48), Sheet(4), Sheet(5)], landscape, true);
        Assert.Equal(3, pages.Count);
        Assert.Equal(48, Assert.Single(pages[0].Reports).RowCount);
        Assert.Equal(48, Assert.Single(pages[1].Reports).RowCount);
        Assert.Equal(new[] { 4, 5 }, pages[2].Reports.Select(s => s.RowCount));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DifferentStockReservesItsOwnMetricsAndKeepsTheTableInBounds(bool landscape)
    {
        var page = Assert.Single(ReportPagination.Build([Sheet(15), Sheet(27, 3000, 1500)], landscape, true));
        Assert.Equal(2, page.Reports.Count);
        Assert.Equal(ReportPagination.PageHeight(landscape) - 35 - 56, page.Reports.Sum(s => s.SlotHeight), 5);
        foreach (var slice in page.Reports)
        {
            double table = slice.SlotHeight - 34 - 14 - 10;
            if (!landscape) table -= slice.DiagramHeight + 18;
            Assert.True(table >= 15 + slice.TableLines * ReportPagination.MinRowHeight - .001);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SingleSheetUsesEveryAvailableLineBeforeContinuing(bool landscape)
    {
        var pages = ReportPagination.Build([Sheet(300)], landscape, false);
        int limit = pages[0].Reports[0].RowCount;
        Assert.True(limit >= 40);
        Assert.Single(ReportPagination.Build([Sheet(limit)], landscape, false));
        var over = ReportPagination.Build([Sheet(limit + 1)], landscape, false);
        Assert.Equal(2, over.Count);
        var last = Assert.Single(over[1].Reports);
        Assert.Equal(limit, last.RowStart);
        Assert.Equal(1, last.RowCount);
        Assert.Equal(0, last.DiagramHeight);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void EachTableRowAppearsExactlyOnceInOrder(bool landscape, bool twoPerPage)
    {
        int[] counts = [0, 12, 153, 66, 18, 19, 125, 27, 15, 301, 7];
        var pages = ReportPagination.Build(counts.Select(n => Sheet(n)).ToArray(), landscape, twoPerPage);
        for (int index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            Assert.Equal(index + 1, page.Number);
            Assert.Equal(pages.Count, page.PageCount);
            Assert.InRange(page.SlotCount, 1, twoPerPage ? 2 : 1);
            Assert.Equal(Enumerable.Range(0, page.SlotCount), page.Reports.Select(r => r.Slot));
            foreach (var s in page.Reports)
            {
                Assert.InRange(s.Columns, 1, landscape ? 3 : 2);
                if (page.SlotCount > 1) continue;
                double table = ReportPagination.PageHeight(landscape) - 35 - (landscape ? 66 : 106)
                    - s.DiagramHeight - (s.PartPageIndex > 0 ? 28 : landscape ? 54 : 73);
                Assert.True(table >= 15 + s.TableLines * ReportPagination.MinRowHeight - .001);
            }
        }
        var slices = pages.SelectMany(page => page.Reports).ToLookup(r => r.SheetIndex);
        Assert.Equal(Enumerable.Range(0, counts.Length), slices.Select(group => group.Key));
        foreach (var group in slices)
        {
            Assert.Equal(Enumerable.Range(0, group.Count()), group.Select(r => r.PartPageIndex));
            Assert.Equal(Enumerable.Range(0, counts[group.Key]), group.SelectMany(r => Enumerable.Range(r.RowStart, r.RowCount)));
        }
    }
}
