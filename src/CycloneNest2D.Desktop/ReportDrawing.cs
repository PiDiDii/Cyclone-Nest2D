using System.Globalization;
using System.Windows.Media;
using CycloneNest2D.UI;
using PdfSharp.Drawing;

namespace CycloneNest2D.Desktop;

/// <summary>Primitives in PDF points shared by the PDF, print and WPF drawing contexts.</summary>
internal sealed class ReportDrawing(XGraphics graphics, ReportSelection? selection, ReportPreviewDetail? preview = null)
{
    public XGraphics Graphics { get; } = graphics;
    public ReportSelection? Selection { get; } = selection;
    // Print also uses a WPF canvas. Only screen callers supply a pixel scale.
    public ReportPreviewDetail? Preview { get; } = preview;
    private readonly Dictionary<(double, bool), XFont> _fonts = [];
    private readonly Dictionary<(string, double, bool), double> _widths = [];

    public static readonly XSolidBrush Navy = Color(0x102B43);
    public static readonly XSolidBrush Ink = Color(0x16314C);
    public static readonly XSolidBrush Muted = Color(0x435D73);
    public static readonly XSolidBrush Blue = Color(0x1556B5);
    public static readonly XSolidBrush Teal = Color(0x00786C);
    public static readonly XSolidBrush Rule = Color(0xC4D2DE);
    public static readonly XSolidBrush Header = Color(0xE9F0F6);
    public static readonly XSolidBrush Stripe = Color(0xF7FAFD);
    private static readonly XSolidBrush[] Palette =
    [
        Color(0xBCD9FA), Color(0xABE4D9), Color(0xFFE0A7), Color(0xD8CCF6), Color(0xFAC3AC),
        Color(0xCBDDA7), Color(0xF8C7DD), Color(0x93D5ED), Color(0xE7C48E)
    ];

    public static XSolidBrush Tint(int id) => Palette[(id - 1) % Palette.Length];

    private static XSolidBrush Color(int rgb) =>
        new(XColor.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255));

    private static readonly CultureInfo Numbers = CultureInfo.GetCultureInfo("vi-VN");
    public static string Num(double n) => n.ToString("0.##", Numbers);
    public static string Mm(double n) => n.ToString("0.###", Numbers) + " mm";
    public static string Percent(double n) => (100 * n).ToString("0.00", Numbers) + "%";
    public static string Area(double mm2, bool part = false) =>
        (mm2 / 1_000_000).ToString(part ? "0.000" : "0.00", Numbers);

    private XFont Font(double size, bool bold)
    {
        if (!_fonts.TryGetValue((size, bold), out var font))
        {
            font = new XFont("Segoe UI", size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
            _fonts.Add((size, bold), font);
        }
        return font;
    }

    public double Measure(string text, double size, bool bold = false)
    {
        var key = (text, size, bold);
        if (!_widths.TryGetValue(key, out double width))
            _widths[key] = width = Graphics.MeasureString(text, Font(size, bold)).Width;
        return width;
    }

    // x is the alignment anchor, y is the vertical centre of the line.
    public void Text(string text, double x, double y, double size, double limit,
        bool bold = false, XBrush? color = null, XStringAlignment align = XStringAlignment.Near)
    {
        if (string.IsNullOrEmpty(text) || limit <= 0) return;
        double width = Measure(text, size, bold);
        if (width > limit)
        {
            size *= limit / width;
            width = limit;
        }
        x -= align == XStringAlignment.Center ? width / 2 : align == XStringAlignment.Far ? width : 0;
        Graphics.DrawString(text, Font(size, bold), color ?? Ink, x, y + 0.34 * size);
    }

    public void Line(double x, double y, double x2, double y2, double weight = .55, XSolidBrush? brush = null) =>
        Graphics.DrawLine(new XPen((brush ?? Rule).Color, weight), x, y, x2, y2);

    public void Hatch(XRect box, double step)
    {
        Graphics.DrawRectangle(Stripe, box);
        var pen = new XPen(XColor.FromArgb(203, 212, 222), .36);
        for (double i = step; i < box.Width + box.Height; i += step)
            Graphics.DrawLine(pen, box.X + Math.Max(0, i - box.Height), box.Y + Math.Min(i, box.Height),
                box.X + Math.Min(i, box.Width), box.Y + Math.Max(0, i - box.Width));
    }

    public void Badge(XRect box, int id, double size, XBrush? fill = null, XBrush? color = null)
    {
        double cut = Math.Min(box.Width, box.Height) * .15;
        Graphics.DrawPolygon(fill ?? Blue,
            [new XPoint(box.Left, box.Top), new(box.Right, box.Top), new(box.Right, box.Bottom - cut),
             new(box.Right - cut, box.Bottom), new(box.Left, box.Bottom)], XFillMode.Winding);
        Text(id.ToString("D2"), box.X + box.Width / 2, box.Y + box.Height * .48, size, box.Width - 2,
            true, color ?? XBrushes.White, XStringAlignment.Center);
    }

    public void Logo(double x, double y, double scale = 1)
    {
        XSolidBrush[] colors = [Ink, Color(0x4397D9), Blue];
        for (int i = 2; i >= 0; i--)
        {
            double top = y + 3 * i * scale;
            Graphics.DrawPolygon(new XPen(XColors.White, .36 * scale), colors[i],
                [new XPoint(x, top + 2.5 * scale), new(x + 7 * scale, top),
                 new(x + 14 * scale, top + 2.5 * scale), new(x + 7 * scale, top + 5 * scale)], XFillMode.Winding);
        }
    }
}
