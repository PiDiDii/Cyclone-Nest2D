using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed record ReportSheetInfo(int PartCount, SheetDefinition Definition);
public sealed record ReportSlice(int SheetIndex, int PartPageIndex, int Slot, int RowStart, int RowCount,
    int Columns, double DiagramHeight, double SlotHeight = 0)
{
    public int TableLines => (RowCount + Columns - 1) / Columns;
}

public sealed record ReportPage(IReadOnlyList<ReportSlice> Reports, int SlotCount, int Number, int PageCount);

/// <summary>One A4 layout in printer points, used unchanged by preview, print and PDF.</summary>
public static class ReportPagination
{
    public const double Margin = 22, Footer = 35, TableHeader = 15;
    public const double MinRowHeight = 11.5;
    public const double PairTableTitle = 18;
    private const double ComfortableRow = 14;

    public static double PageWidth(bool landscape) => landscape ? 842 : 595;
    public static double PageHeight(bool landscape) => PageWidth(!landscape);
    public static double SingleTop(bool landscape) => landscape ? 66 : 106;
    public static double PairTop(bool landscape, bool shared) => shared && !landscape ? 88 : 56;

    /// <summary>Use inclusive, one-based preview page numbers. Keep the original footers and slices.</summary>
    public static IReadOnlyList<ReportPage> SelectRange(IReadOnlyList<ReportPage> pages, int fromPage, int toPage)
    {
        if (fromPage < 1 || toPage < fromPage || toPage > pages.Count)
            throw new ArgumentException($"Khoảng trang phải nằm trong giới hạn từ 1 đến {pages.Count} và theo thứ tự tăng dần.");
        return pages.Skip(fromPage - 1).Take(toPage - fromPage + 1).ToArray();
    }

    public static IReadOnlyList<ReportPage> Build(IReadOnlyList<ReportSheetInfo> sheets, bool landscape, bool twoPerPage)
    {
        var pages = new List<ReportSlice[]>();
        for (int index = 0; index < sheets.Count; index++)
        {
            var sheet = sheets[index];
            if (twoPerPage && index + 1 < sheets.Count &&
                TryPair(index, sheet, sheets[index + 1], landscape) is { } pair)
            {
                pages.Add(pair);
                index++;
                continue;
            }

            // If pairing would spill a table, keep its diagram and rows together on a full page first.
            int start = 0, partPage = 0;
            do
            {
                var slice = Single(index, sheet, landscape, start, partPage++);
                pages.Add([slice]);
                start += slice.RowCount;
            } while (start < sheet.PartCount);
        }
        return pages.Select((reports, i) => new ReportPage(reports, reports.Length, i + 1, pages.Count)).ToArray();
    }

    private static ReportSlice Single(int index, ReportSheetInfo sheet, bool landscape, int start, int partPage)
    {
        bool continued = partPage > 0;
        int maxColumns = landscape ? 3 : 2;
        // Reserve dimension lines, the legend and title below the diagram, or just the continuation heading.
        double available = PageHeight(landscape) - Footer - SingleTop(landscape) - TableHeader
            - (continued ? 28 : landscape ? 54 : 73);
        double fullWidthHeight = (PageWidth(landscape) - 2 * Margin - 18) * Aspect(sheet);
        double preferred = continued ? 0 : Math.Min(fullWidthHeight, available * .78);
        double minimum = Math.Min(preferred, landscape ? 200 : 180);
        int capacity = (int)Math.Floor((available - minimum) / MinRowHeight) * maxColumns;
        int count = Math.Min(sheet.PartCount - start, capacity);
        int columns = 1;
        while (columns < maxColumns && Lines(count, columns) * ComfortableRow > available - preferred * .8)
            columns++;
        int lines = Lines(count, columns);
        double chart = Math.Min(preferred, Math.Max(minimum, available - lines * ComfortableRow));
        return new ReportSlice(index, partPage, 0, start, count, columns, chart);
    }

    private static ReportSlice[]? TryPair(int index, ReportSheetInfo a, ReportSheetInfo b, bool landscape)
    {
        bool shared = a.Definition == b.Definition;
        double available = PageHeight(landscape) - Footer - PairTop(landscape, shared);
        double contentWidth = PageWidth(landscape) - 2 * Margin;
        // Each sheet has a metrics line, optional stock line and bottom padding.
        double reserved = 34 + (shared ? 0 : 14) + 10 + TableHeader + (landscape ? 0 : PairTableTitle);
        double MinHeight(ReportSheetInfo sheet, int columns)
        {
            double rows = Lines(sheet.PartCount, columns) * MinRowHeight;
            return reserved + (landscape ? Math.Max(122, rows) : Math.Min(138, contentWidth * Aspect(sheet)) + rows);
        }

        // A second column beside the landscape diagram costs drawing width. Use it on the longer list first.
        int ca = landscape ? 1 : 2, cb = ca;
        if (landscape && MinHeight(a, ca) + MinHeight(b, cb) > available)
        {
            if (a.PartCount > b.PartCount) ca = 2;
            else cb = 2;
            if (MinHeight(a, ca) + MinHeight(b, cb) > available) ca = cb = 2;
        }
        double minA = MinHeight(a, ca), minB = MinHeight(b, cb);
        if (minA + minB > available) return null;

        // Share the spare height between both diagrams, giving longer tables the extra rows they need.
        double firstHeight = (available + minA - minB) / 2;
        ReportSlice Slot(ReportSheetInfo sheet, int slot, int columns, double height)
        {
            double diagram = landscape ? height - reserved + TableHeader :
                Math.Min(contentWidth * Aspect(sheet), height - reserved - Lines(sheet.PartCount, columns) * MinRowHeight);
            return new ReportSlice(index + slot, 0, slot, 0, sheet.PartCount, columns, diagram, height);
        }
        return [Slot(a, 0, ca, firstHeight), Slot(b, 1, cb, available - firstHeight)];
    }

    private static int Lines(int count, int columns) => (count + columns - 1) / columns;
    private static double Aspect(ReportSheetInfo sheet) => sheet.Definition.Height / sheet.Definition.Width;
}
