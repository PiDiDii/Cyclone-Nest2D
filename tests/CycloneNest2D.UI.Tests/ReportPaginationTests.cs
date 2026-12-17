using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

[Trait("Domain", "Report")]
public sealed class ReportPaginationTests
{
    [Fact]
    public void EmptyReportHasNoPagesButAnEmptySheetStillHasADiagram()
    {
        Assert.Empty(ReportPagination.Build([], landscape: true, twoPerPage: false));
        var page = Assert.Single(ReportPagination.Build([0], landscape: true, twoPerPage: true));
        Assert.Equal(1, page.SlotCount);
        Assert.Equal(new ReportSlice(0, 0, 0, 0, 0), Assert.Single(page.Reports));
    }

    [Theory]
    [InlineData(true, 12, 22, 52)]
    [InlineData(false, 18, 32, 36)]
    public void LongerTableUsesFullPageBeforeUnpairedLastSheet(
        bool landscape, int singleFirst, int pairedNext, int singleNext)
    {
        int sharedRows = 12 + pairedNext;
        int[] counts = [sharedRows, sharedRows + singleNext + 1, singleFirst];
        var pages = ReportPagination.Build(counts, landscape, twoPerPage: true);

        Assert.Equal(5, pages.Count);
        Assert.Equal(new ReportSlice(0, 0, 0, 0, 12), pages[0].Reports[0]);
        Assert.Equal(new ReportSlice(1, 0, 1, 0, 12), pages[0].Reports[1]);
        Assert.Equal(new ReportSlice(0, 1, 0, 12, pairedNext), pages[1].Reports[0]);
        Assert.Equal(new ReportSlice(1, 1, 1, 12, pairedNext), pages[1].Reports[1]);
        Assert.Equal(new ReportSlice(1, 2, 0, sharedRows, singleNext), Assert.Single(pages[2].Reports));
        Assert.Equal(new ReportSlice(1, 3, 0, sharedRows + singleNext, 1), Assert.Single(pages[3].Reports));
        Assert.Equal(new ReportSlice(2, 0, 0, 0, singleFirst), Assert.Single(pages[4].Reports));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void EachTableRowAppearsExactlyOnceInOrder(bool landscape, bool twoPerPage)
    {
        int[] counts = [0, 12, 153, 66, 18, 19, 125];
        var pages = ReportPagination.Build(counts, landscape, twoPerPage);
        for (int index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            Assert.Equal(index + 1, page.Number);
            Assert.Equal(pages.Count, page.PageCount);
            Assert.InRange(page.SlotCount, 1, twoPerPage ? 2 : 1);
            Assert.Equal(Enumerable.Range(0, page.SlotCount), page.Reports.Select(r => r.Slot));
        }

        var slices = pages.SelectMany(page => page.Reports).ToLookup(r => r.SheetIndex);
        Assert.Equal(Enumerable.Range(0, counts.Length), slices.Select(group => group.Key));
        foreach (var group in slices)
        {
            Assert.Equal(Enumerable.Range(0, group.Count()), group.Select(r => r.PartPageIndex));
            Assert.Equal(Enumerable.Range(0, counts[group.Key]),
                group.SelectMany(r => Enumerable.Range(r.RowStart, r.RowCount)));
        }
    }
}
