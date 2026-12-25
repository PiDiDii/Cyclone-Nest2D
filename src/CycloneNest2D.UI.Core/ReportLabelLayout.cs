using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

// Centre relative to the top left of the part in page points, clockwise angle in degrees.
public readonly record struct ReportLabel(string Text, double X, double Y, double Width, double Height,
    double FontSize, double Angle, string[]? Lines = null)
{
    internal static double Spacing(double font) => font * 1.12;
    public double LineSpacing => Spacing(FontSize);
}

public static class ReportLabelLayout
{
    private static readonly (double X, double Y)[] Candidates =
    [
        (0, 0), (0, -.22), (0, .22), (0, -.5), (0, .5), (-.5, 0), (.5, 0),
        (0, -.94), (0, .94), (-.94, 0), (.94, 0), (-.65, -.65), (.65, -.65),
        (-.65, .65), (.65, .65), (0, -1), (0, 1), (-1, 0), (1, 0)
    ];

    public static double LongestEdgeAngle(IEnumerable<Seg> segments)
    {
        double longest = 0, angle = 0;
        foreach (var segment in segments)
        {
            if (segment is not LineSeg line) continue;
            double dx = line.X2 - line.X1, dy = line.Y2 - line.Y1;
            double lengthSquared = dx * dx + dy * dy;
            if (lengthSquared <= longest) continue;
            longest = lengthSquared;
            // DXF axes point up, page axes point down. Reversing an edge must not invert the text.
            angle = Math.Atan2(-dy, dx) * 180 / Math.PI;
            if (angle >= 90) angle -= 180;
            if (angle < -90) angle += 180;
        }
        return angle;
    }

    /// <summary>Returns null only after both the requested name and a compact ID fail to fit.</summary>
    public static ReportLabel? FindInline(double width, double height, string? name, string id,
        bool compact, double edgeAngle, Func<string, double, double> measure, Func<double, double, bool>? contains)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            // Try the full name horizontally before spending space on rotation or switching to the ID.
            for (int font = compact ? 9 : 11; font >= 5; font--)
                if (Fit(name, font, 0) is { } horizontal) return horizontal;

            ReadOnlySpan<double> angles = [-90, edgeAngle, -45, 45, -30, 30, -60, 60, -15, 15, -75, 75];
            for (int font = compact ? 9 : 11; font >= 5; font--)
            {
                foreach (double angle in angles)
                    if (angle != 0 && Fit(name, font, angle) is { } rotated) return rotated;
            }

            // Keep a complete code legible on short parts. Try natural breaks before the ID.
            for (double font = 8; font >= 4.5; font -= .5)
            {
                if (FitName(name, font, 0, width) is { } flat) return flat;
                if (FitName(name, font, -90, height) is { } upright) return upright;
                if (edgeAngle is not (0 or -90) &&
                    FitName(name, font, edgeAngle, Math.Max(width, height)) is { } slanted) return slanted;
            }
        }

        for (int font = compact ? 10 : 12; font >= 5; font--)
        {
            if (Fit(id, font, 0) is { } horizontal) return horizontal;
            if (Fit(id, font, -90) is { } vertical) return vertical;
            if (edgeAngle is not (0 or -90) && Fit(id, font, edgeAngle) is { } angled) return angled;
        }
        // A strip can still fit the digits without the usual padding.
        return Fit(id, 4.5, 0, tight: true) ?? Fit(id, 4.5, -90, tight: true)
            ?? (edgeAngle is not (0 or -90) ? Fit(id, 4.5, edgeAngle, tight: true) : null);

        ReportLabel? FitName(string code, double font, double angle, double available)
        {
            const double padding = 1.2;
            if (Math.Min(width, height) < font + padding || available <= padding) return null;
            double limit = available - padding;
            double fullWidth = measure(code, font);
            if (fullWidth <= limit)
                return Place(code, font, angle, fullWidth + padding, font + padding);
            double spacing = ReportLabel.Spacing(font);
            if (Math.Min(width, height) < font + spacing + padding || fullWidth > 3 * limit) return null;
            // A dash can move to the next line when e.g. "DB-X3" fits but "DB-X3-" does not.
            var lines = Wrap(code, font, limit, measure, false) ?? Wrap(code, font, limit, measure, true);
            if (lines == null) return null;
            return Place(code, font, angle, lines.Max(line => measure(line, font)) + padding,
                font + (lines.Length - 1) * spacing + padding, lines);
        }

        ReportLabel? Fit(string text, double font, double angle, bool tight = false)
        {
            double h = tight ? 3.2 : font + 1.5;
            if (Math.Min(width, height) < h) return null;
            double w = measure(text, font) + (tight ? 0 : 3);
            return Place(text, font, angle, w, h);
        }

        ReportLabel? Place(string text, double font, double angle, double w, double h, string[]? lines = null)
        {
            var (sin, cos) = Math.SinCos(angle * Math.PI / 180);
            double dx = (width - Math.Abs(cos) * w - Math.Abs(sin) * h) / 2;
            double dy = (height - Math.Abs(sin) * w - Math.Abs(cos) * h) / 2;
            if (dx < -1e-6 || dy < -1e-6) return null;

            foreach (var (ux, uy) in Candidates)
            {
                double x = width / 2 + ux * Math.Max(0, dx - .25);
                double y = height / 2 + uy * Math.Max(0, dy - .25);
                if (contains == null || FitsMaterial(contains, x, y, w, h, cos, sin))
                    return new ReportLabel(text, x, y, w, h, font, angle, lines);
            }
            return null;
        }
    }

    // Break only at separators, retaining every character of the original part code.
    private static string[]? Wrap(string code, double font, double limit, Func<string, double, double> measure,
        bool breakBeforeSeparator)
    {
        var lines = new List<string>(3);
        int start = 0, lastBreak = 0;
        for (int end = 1; end <= code.Length; end++)
        {
            if (end < code.Length && code[breakBeforeSeparator ? end : end - 1] is not ('-' or '_' or ' ' or '/')) continue;
            if (measure(code[start..end], font) > limit)
            {
                if (lastBreak == start || lines.Count == 2) return null;
                lines.Add(code[start..lastBreak]);
                start = lastBreak;
                if (measure(code[start..end], font) > limit) return null;
            }
            lastBreak = end;
        }
        lines.Add(code[start..]);
        return lines.ToArray();
    }

    private static bool FitsMaterial(Func<double, double, bool> contains, double x, double y,
        double w, double h, double cos, double sin)
    {
        // Probe the rotated footprint, not its axis-aligned bounding box. Small perforations may
        // fall under the background, but a label must not bridge a large void or a concave notch.
        bool OnPart(double u, double v)
        {
            double px = x + u * cos - v * sin, py = y + u * sin + v * cos;
            const double radius = 1.5;
            return contains(px, py) ||
                (contains(px - radius, py) && contains(px + radius, py)) ||
                (contains(px, py - radius) && contains(px, py + radius));
        }
        if (!OnPart(0, 0)) return false;
        double across = Math.Max(0, h / 2 - .4);
        double along = Math.Max(0, w / 2 - .4);
        for (int i = -2; i <= 2; i++)
        {
            double u = along * i / 2;
            if (!OnPart(u, -across) || !OnPart(u, across)) return false;
        }
        return true;
    }
}
