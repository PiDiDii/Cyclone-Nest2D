using System.Windows.Controls;
using System.Windows.Media;
using CycloneNest2D.UI;
using PdfSharp.Drawing;
using static CycloneNest2D.Desktop.ReportDrawing;
using static PdfSharp.Drawing.XStringAlignment;

namespace CycloneNest2D.Desktop;

internal static class ReportPageRenderer
{
    private const double Margin = 22;

    public static Canvas CreatePreview(NestingReportDocument report, ReportPage page, NestingPageOrientation orientation,
        PartLabelMode partLabel, Action<int, int>? onSelect = null)
    {
        double width = NestingReportPagePlan.PageWidthDip(orientation);
        double height = NestingReportPagePlan.PageHeightDip(orientation);
        var canvas = new Canvas { Width = width, Height = height, Background = Brushes.White, ClipToBounds = true };
        var drawing = new DrawingGroup();
        var selection = onSelect == null ? null : new ReportSelection();
        var size = new XSize(width / NestingReportPagePlan.DipPerPoint, height / NestingReportPagePlan.DipPerPoint);
        // XGraphics owns the DrawingContext and converts points to WPF device-independent pixels.
        using (var gfx = XGraphics.FromDrawingContext(drawing.Open(), size, XGraphicsUnit.Point))
            Draw(gfx, report, page, orientation, partLabel, selection);
        drawing.Freeze();
        canvas.Children.Add(new Image { Source = new DrawingImage(drawing), Width = width, Height = height });
        if (onSelect != null) selection?.Attach(canvas, onSelect);
        return canvas;
    }

    public static void Draw(XGraphics graphics, NestingReportDocument report, ReportPage page,
        NestingPageOrientation orientation, PartLabelMode partLabel, ReportSelection? selection = null)
    {
        var d = new ReportDrawing(graphics, selection);
        bool landscape = orientation == NestingPageOrientation.Landscape;
        double width = graphics.PageSize.Width, height = graphics.PageSize.Height;
        double footer = height - 35;
        graphics.DrawRectangle(XBrushes.White, 0, 0, width, height);
        var first = report.SheetSummaries[page.Reports[0].SheetIndex];
        bool continued = page.Reports[0].PartPageIndex > 0;
        if (page.SlotCount == 1)
        {
            Single(d, report, first, page.Reports[0], partLabel, width, footer, landscape);
        }
        else
        {
            var second = report.SheetSummaries[page.Reports[1].SheetIndex];
            bool shared = first.Definition == second.Definition;
            double top = PairHeader(d, report, first, width, shared, landscape, continued);
            double slotHeight = (footer - top) / 2;
            d.Line(Margin, top + slotHeight, width - Margin, top + slotHeight, .85);
            foreach (var slice in page.Reports)
                PairSlot(d, report, report.SheetSummaries[slice.SheetIndex], slice, partLabel,
                    new XRect(Margin, top + slice.Slot * slotHeight, width - 2 * Margin, slotHeight), landscape, shared);
            if (!continued) Legend(d, width / 2 - 26, footer + 12);
        }
        d.Line(Margin, footer, width - Margin, footer, .65);
        d.Logo(Margin, footer + 7);
        d.Text("Cyclone Nest2D", Margin + 19, footer + 12, 9, 115, true);
        d.Text($"Trang {page.Number:00} / {page.PageCount:00}", width - Margin, footer + 12, 9, 130, true, Ink, Far);
    }

    private static void Single(ReportDrawing d, NestingReportDocument report, NestingSheetSummary model,
        ReportSlice slice, PartLabelMode label, double width, double bottom, bool landscape)
    {
        bool continued = slice.PartPageIndex > 0;
        double right = width - Margin, content = right - Margin;
        double metricLeft = landscape ? right - 545 : Margin;
        d.Badge(new(Margin, 17, 34, 34), model.NestNumber, 17.5);
        d.Text(continued ? "Danh mục chi tiết" : "Sơ đồ cắt", 66, 25, 17, 190, true, Navy);
        d.Text($"{report.ProjectName}   /   {model.PlateName}", 66, 44, 9.5,
            (landscape ? metricLeft : right) - 73, false, Muted);
        Metrics(d, metricLeft, landscape ? 19 : 61, right - metricLeft,
            [("VẬT LIỆU", model.Sheet.Material, 86), ("ĐỘ DÀY", Mm(model.Sheet.Thickness), 82),
             ("SỐ TẤM", model.PlateQuantity.ToString(), 72), ("HIỆU SUẤT NEST", Percent(model.NestEfficiency), 113),
             ("HAO PHÍ", Percent(model.WasteRate), 96), ("SỬ DỤNG", Percent(model.SheetUtilization), 96)]);
        double top = landscape ? 66 : 106;
        if (continued)
        {
            d.Text("Danh mục tiếp theo", Margin, top + 5, 11, 140, true);
            d.Text($"{Stock(model)}   ·   {Count(model)}", right, top + 5, 9, content - 150, false, Muted, Far);
            Table(d, model, slice, new(Margin, top + 20, content, bottom - top - 28),
                split: landscape && slice.RowCount > 26);
            return;
        }

        bool split = landscape && slice.RowCount > 5;
        double chartHeight = landscape ? 325 : Math.Min(
            bottom - top - 92 - 17 * Math.Max(1, slice.RowCount),
            (content - 18) * model.Sheet.Height / model.Sheet.Width);
        var box = new XRect(Margin + 18, top, content - 18, chartHeight);
        var plate = ReportSheetDiagram.Draw(d, report, model, slice.SheetIndex, box, label, compact: false);
        double title = plate.Bottom + 32;
        d.Text("Danh mục chi tiết", Margin, title, 12, 106, true, Navy);
        d.Line(132, title - 5, 132, title + 6);
        d.Text(Count(model), 142, title, 9.6, 155, true, Blue);
        if (!landscape) title += 19;
        Legend(d, right - 341, title);
        foreach (double x in new[] { right - 276, right - 156, right - 87 }) d.Line(x, title - 5, x, title + 5);
        d.Text($"Diện tích tấm  {Area(model.SheetArea)} m²", right - 216, title, 9.25, 113, false, Muted, Center);
        d.Text($"Lề  {Mm(model.Definition.Margin)}", right - 121, title, 9.25, 63, false, Muted, Center);
        d.Text($"Khe hở  {Mm(model.Definition.Spacing)}", right, title, 9.25, 81, false, Muted, Far);
        Table(d, model, slice, new(Margin, title + 13, content, bottom - title - 22), split);
    }

    private static double PairHeader(ReportDrawing d, NestingReportDocument report, NestingSheetSummary first,
        double width, bool shared, bool landscape, bool continued)
    {
        d.Logo(Margin, 21, 2.1);
        d.Text(continued ? "Danh mục tiếp theo" : "Sơ đồ cắt", 62, 23, 16.5, 146, true, Navy);
        d.Text($"Dự án   /   {report.ProjectName}", 62, 41, 9.5, landscape ? 165 : 298, false, Muted);
        double right = width - Margin;
        if (shared)
        {
            double x = landscape ? right - 584 : Margin;
            Metrics(d, x, landscape ? 17 : 53, right - x,
                [("VẬT LIỆU", first.Sheet.Material, 91), ("ĐỘ DÀY", Mm(first.Sheet.Thickness), 85),
                 ("KHỔ TẤM", $"{Num(first.Sheet.Width)} × {Mm(first.Sheet.Height)}", 147),
                 ("DIỆN TÍCH TẤM", $"{Area(first.SheetArea)} m²", 108),
                 ("LỀ", Mm(first.Definition.Margin), 73), ("KHE HỞ", Mm(first.Definition.Spacing), 80)]);
        }
        else
            Metrics(d, right - 204, 17, 204, [("VẬT LIỆU", first.Sheet.Material, 1), ("ĐỘ DÀY", Mm(first.Sheet.Thickness), 1)]);
        double top = shared && !landscape ? 88 : 56;
        d.Line(Margin, top, right, top, .9, Navy);
        return top;
    }

    private static void PairSlot(ReportDrawing d, NestingReportDocument report, NestingSheetSummary model,
        ReportSlice slice, PartLabelMode label, XRect slot, bool landscape, bool shared)
    {
        double x = slot.X, y = slot.Y + 19;
        d.Badge(new(x, y - 9, 25, 19), model.NestNumber, 11);
        d.Text(model.PlateName, x + 32, y, 11.7, 103, true);
        d.Text($"{model.PlateQuantity} tấm", x + 138, y, 9.4, 38, false, Muted);
        void Rate(double left, string name, double value, double span, XBrush? accent = null)
        {
            d.Line(left, y - 6, left, y + 6);
            d.Text(name, left + 8, y, 8.5, span - 51, false, Muted);
            d.Text(Percent(value), left + span - 6, y, 9.5, 38, true, accent ?? Ink, Far);
        }
        Rate(x + 179, "Hiệu suất nest", model.NestEfficiency, 121);
        Rate(x + 300, "Hao phí", model.WasteRate, 96);
        Rate(x + 396, "Sử dụng", model.SheetUtilization, 99, Teal);
        double top = y + 15, bottom = slot.Bottom - 10;
        if (!shared)
        {
            d.Text(Stock(model), x, top + 2, 9.2, 490, false, Muted);
            top += 14;
        }
        if (slice.PartPageIndex > 0)
        {
            d.Text(Count(model), slot.Right, y, 9, slot.Width - 500, true, Blue, Far);
            Table(d, model, slice, new(x, top, slot.Width, bottom - top), split: true);
            return;
        }

        if (landscape)
        {
            const double chartWidth = 496;
            var chart = new XRect(x, top, chartWidth, bottom - top);
            ReportSheetDiagram.Draw(d, report, model, slice.SheetIndex, chart, label, compact: true);
            double left = chart.Right + 15;
            d.Text("Danh mục chi tiết", left, y, 10.5, 127, true);
            d.Text(Count(model), slot.Right, y, 9.4, 145, true, Blue, Far);
            Table(d, model, slice, new(left, top, slot.Right - left, bottom - top), split: false);
        }
        else
        {
            double chartHeight = Math.Min(slot.Width * model.Sheet.Height / model.Sheet.Width,
                bottom - top - 36 - Math.Max(1, (slice.RowCount + 1) / 2) * 15);
            var chart = new XRect(x, top, slot.Width, chartHeight);
            ReportSheetDiagram.Draw(d, report, model, slice.SheetIndex, chart, label, compact: true);
            d.Text("Danh mục chi tiết", x, chart.Bottom + 9, 10, 128, true);
            d.Text(Count(model), slot.Right, chart.Bottom + 9, 9, 160, true, Blue, Far);
            Table(d, model, slice, new(x, chart.Bottom + 18, slot.Width, bottom - chart.Bottom - 18), split: true);
        }
    }

    private static string Stock(NestingSheetSummary model) =>
        $"{Num(model.Sheet.Width)} × {Mm(model.Sheet.Height)}   ·   {Area(model.SheetArea)} m²   ·   " +
        $"Lề {Mm(model.Definition.Margin)}   ·   Khe hở {Mm(model.Definition.Spacing)}";

    private static string Count(NestingSheetSummary model) =>
        $"{model.Parts.Count} mã  ·  {model.Sheet.Placements.Count} chi tiết";

    private static void Legend(ReportDrawing d, double x, double y)
    {
        var box = new XRect(x, y - 5, 14, 10);
        d.Hatch(box, 4);
        d.Graphics.DrawRectangle(new XPen(Muted.Color, .4), box);
        d.Text("Phần dư", x + 19, y, 8.9, 45, false, Muted);
    }

    private static void Metrics(ReportDrawing d, double x, double top, double width,
        (string Label, string Value, double Weight)[] fields)
    {
        double unit = width / fields.Sum(f => f.Weight);
        foreach (var (name, value, weight) in fields)
        {
            double cell = unit * weight;
            d.Line(x, top + 2, x, top + 28, .63);
            d.Text(name, x + cell / 2, top + 5, 7.5, cell - 8, false, Muted, Center);
            d.Text(value, x + cell / 2, top + 21, 12.6, cell - 9, true, name == "SỬ DỤNG" ? Teal : Ink, Center);
            x += cell;
        }
    }

    private static void Table(ReportDrawing d, NestingSheetSummary model, ReportSlice slice, XRect box, bool split)
    {
        int perColumn = split ? (slice.RowCount + 1) / 2 : slice.RowCount;
        double width = split ? (box.Width - 16) / 2 : box.Width;
        bool compact = width < 350, wide = width > 430;
        double[] edges = compact ? [0, .092, .475, .774, .916, 1] :
            wide ? [0, .074, .38, .64, .836, 1] : [0, .092, .487, .754, .913, 1];
        string[] heads = ["ID", "Mã chi tiết", "Kích thước (mm)", compact ? "m²/ct" : "m²/chi tiết", wide ? "Số lượng" : "SL"];
        double header = compact ? 16 : 17;
        double height = Math.Min(wide ? 27 : 25, (box.Height - header) / Math.Max(1, perColumn));
        for (int col = 0; col < (split && slice.RowCount > 1 ? 2 : 1); col++)
        {
            double left = box.X + col * (width + 16);
            double CellWidth(int j) => width * (edges[j + 1] - edges[j]);
            double Middle(int j) => left + width * edges[j] + CellWidth(j) / 2;
            d.Graphics.DrawRectangle(Header, left, box.Top, width, header);
            for (int j = 0; j < heads.Length; j++)
                d.Text(heads[j], j == 1 ? left + width * edges[1] + 4 : Middle(j), box.Top + header * .47,
                    compact ? 7.6 : 8.2, CellWidth(j) - 4, true, Ink, j == 1 ? Near : Center);

            int count = Math.Min(perColumn, slice.RowCount - col * perColumn);
            for (int i = 0; i < count; i++)
            {
                var part = model.Parts[slice.RowStart + col * perColumn + i];
                double y = box.Y + header + height * i, cy = y + height / 2;
                var row = new XRect(left, y, width, height);
                d.Selection?.Add(slice.SheetIndex, part.Id, new RectangleGeometry(new(left, y, width, height)));
                d.Graphics.DrawRectangle(i % 2 == 0 ? XBrushes.White : Stripe, row);
                double badgeWidth = Math.Min(compact ? 19 : 24, CellWidth(0) - 3);
                double badgeHeight = Math.Min(compact ? 12.6 : 14.3, height - 2);
                d.Badge(new(Middle(0) - badgeWidth / 2, cy - badgeHeight / 2, badgeWidth, badgeHeight),
                    part.Id, compact ? 8.5 : 9.5, Tint(part.Id), Navy);
                double textSize = compact ? 8.2 : wide ? 10.1 : 9.2;
                PartName(d, part.Name, left + width * edges[1] + 4, cy, textSize, CellWidth(1) - 7, height);
                d.Text($"{Num(part.Width)} × {Num(part.Height)}", Middle(2), cy, textSize, CellWidth(2) - 4, false, Ink, Center);
                d.Text(Area(part.AreaPerPart, true), Middle(3), cy, textSize, CellWidth(3) - 4, false, Ink, Center);
                d.Text(part.QuantityOnSheet.ToString(), Middle(4), cy, textSize + 1, CellWidth(4) - 3, true, Ink, Center);
                d.Line(left, y + height, left + width, y + height, .4);
            }
        }
    }

    private static void PartName(ReportDrawing d, string name, double x, double cy, double size, double width, double height)
    {
        if (d.Measure(name, 7, true) <= width || name.Length < 2)
        {
            d.Text(name, x, cy, size, width, true);
            return;
        }

        // Keep long part numbers complete; use two lines before reducing the type size.
        int middle = name.Length / 2;
        int split = Enumerable.Range(1, name.Length - 1)
            .Where(i => Math.Abs(i - middle) <= name.Length / 6 && name[i - 1] is ' ' or '_' or '-')
            .DefaultIfEmpty(middle).MinBy(i => Math.Abs(i - middle));
        if (char.IsLowSurrogate(name[split])) split++;
        string top = name[..split].TrimEnd(), bottom = name[split..].TrimStart();
        double line = Math.Min(size, height * .43);
        double widest = Math.Max(d.Measure(top, line, true), d.Measure(bottom, line, true));
        if (widest > width) line *= width / widest;
        d.Text(top, x, cy - line * .55, line, width, true);
        d.Text(bottom, x, cy + line * .55, line, width, true);
    }
}
