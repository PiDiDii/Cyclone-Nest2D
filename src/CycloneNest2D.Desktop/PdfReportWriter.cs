using System.IO;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace CycloneNest2D.Desktop;

internal static class PdfReportWriter
{
    public static void Write(NestingReportDocument report, string path, NestingPageOrientation orientation,
        NestingPageLayout layout, PartLabelMode partLabel, ReportPageSelection pageSelection, int fromPage, int toPage)
    {
        bool landscape = orientation == NestingPageOrientation.Landscape;
        var allPages = NestingReportPagePlan.Build(report, orientation, layout);
        var selectedPages = NestingReportPagePlan.SelectPages(allPages, pageSelection, fromPage, toPage);
        if (selectedPages.Count == 0)
            throw new InvalidOperationException("Lựa chọn không bao gồm trang PDF nào.");

        using var document = new PdfDocument();
        document.Info.Title = "Cyclone Nest2D - Báo cáo nesting theo tấm";
        document.Info.Subject = "Thông số và danh mục chi tiết theo từng tấm nesting";
        document.Info.Creator = "Cyclone Nest2D";

        foreach (var item in selectedPages)
        {
            var page = document.AddPage();
            page.Size = PageSize.A4;
            page.Orientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
            using var gfx = XGraphics.FromPdfPage(page);
            ReportPageRenderer.Draw(gfx, report, item, orientation, partLabel);
        }

        CycloneNest2D.UI.ProjectStore.WriteAtomically(path, temporary =>
        {
            document.Save(temporary);
            using var check = File.OpenRead(temporary);
            Span<byte> signature = stackalloc byte[5];
            check.ReadExactly(signature);
            if (!signature.SequenceEqual("%PDF-"u8))
                throw new InvalidDataException("Tệp đã lưu không có chữ ký PDF hợp lệ.");
        });
    }
}
