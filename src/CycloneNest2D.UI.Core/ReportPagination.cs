namespace CycloneNest2D.UI;

public sealed record ReportSlice(int SheetIndex, int PartPageIndex, int Slot, int RowStart, int RowCount);
public sealed record ReportPage(IReadOnlyList<ReportSlice> Reports, int SlotCount, int Number, int PageCount);

public static class ReportPagination
{
    public static IReadOnlyList<ReportPage> Build(IReadOnlyList<int> partCounts, bool landscape, bool twoPerPage)
    {
        var pages = new List<ReportSlice[]>();
        int groupSize = twoPerPage ? 2 : 1;
        for (int first = 0; first < partCounts.Count; first += groupSize)
        {
            var active = Enumerable.Range(first, Math.Min(groupSize, partCounts.Count - first)).ToList();
            int rowStart = 0;
            for (int partPage = 0; active.Count > 0; partPage++)
            {
                int capacity = RowCapacity(landscape, active.Count == 2, partPage == 0);
                var reports = new ReportSlice[active.Count];
                for (int slot = 0; slot < active.Count; slot++)
                {
                    int sheet = active[slot];
                    int rows = Math.Min(capacity, partCounts[sheet] - rowStart);
                    reports[slot] = new ReportSlice(sheet, partPage, slot, rowStart, rows);
                }
                pages.Add(reports);

                // Khi chỉ còn một danh mục, dành toàn bộ trang tiếp theo cho danh mục đó.
                active.RemoveAll(sheet => partCounts[sheet] - rowStart <= capacity);
                rowStart += capacity;
            }
        }
        return pages.Select((reports, index) =>
            new ReportPage(reports, reports.Length, index + 1, pages.Count)).ToArray();
    }

    private static int RowCapacity(bool landscape, bool paired, bool withDiagram)
    {
        if (withDiagram) return landscape || paired ? 12 : 18;
        if (landscape) return paired ? 22 : 52;
        return paired ? 32 : 36;
    }
}
