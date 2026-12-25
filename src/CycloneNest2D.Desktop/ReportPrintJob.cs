using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

// Freeze the preview pagination before opening the printer dialog. Changing printer
// paper settings can scale the page but must not change which sheets it contains.
internal sealed class ReportPrintJob(IReadOnlyList<ReportPage> previewPages, int currentPage,
    NestingPageOrientation orientation, PartLabelMode label)
{
    public PrintDialog CreateDialog()
    {
        var dialog = new PrintDialog
        {
            MinPage = 1,
            MaxPage = (uint)previewPages.Count,
            CurrentPageEnabled = true,
            UserPageRangeEnabled = true,
            PageRange = new PageRange(currentPage),
            PageRangeSelection = PageRangeSelection.AllPages
        };
        dialog.PrintTicket ??= new PrintTicket();
        dialog.PrintTicket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
        dialog.PrintTicket.PageOrientation = orientation == NestingPageOrientation.Landscape
            ? PageOrientation.Landscape : PageOrientation.Portrait;
        return dialog;
    }

    public IReadOnlyList<ReportPage> SelectPages(PrintDialog dialog) => dialog.PageRangeSelection switch
    {
        PageRangeSelection.AllPages => previewPages,
        PageRangeSelection.CurrentPage => ReportPagination.SelectRange(previewPages, currentPage, currentPage),
        PageRangeSelection.UserPages => ReportPagination.SelectRange(previewPages,
            dialog.PageRange.PageFrom, dialog.PageRange.PageTo),
        _ => throw new InvalidOperationException("Lựa chọn trang in không hợp lệ.")
    };

    public FixedDocument CreateDocument(NestingReportDocument report, IReadOnlyList<ReportPage> pages, Size printable)
    {
        var document = new FixedDocument();
        double printableWidth = printable.Width;
        double printableHeight = printable.Height;
        if (!(printableWidth > 0 && printableHeight > 0))
        {
            printableWidth = NestingReportPagePlan.PageWidthDip(orientation);
            printableHeight = NestingReportPagePlan.PageHeightDip(orientation);
        }
        foreach (var page in pages)
        {
            var fixedPage = new FixedPage { Width = printableWidth, Height = printableHeight, Background = Brushes.White };
            var view = new Viewbox
            {
                Width = printableWidth, Height = printableHeight, Stretch = Stretch.Uniform,
                Child = ReportPageRenderer.CreatePreview(report, page, orientation, label)
            };
            fixedPage.Children.Add(view);
            fixedPage.Measure(new Size(printableWidth, printableHeight));
            fixedPage.Arrange(new Rect(0, 0, printableWidth, printableHeight));
            fixedPage.UpdateLayout();
            var content = new PageContent();
            ((IAddChild)content).AddChild(fixedPage);
            document.Pages.Add(content);
        }
        return document;
    }
}
