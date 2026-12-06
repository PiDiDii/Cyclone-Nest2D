using System.Globalization;
using System.Text;
using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public static class ExportService
{
    public static List<string> ExportByMaterial(IReadOnlyList<NestingPatternItem> patterns, string folder, DxfExportOptions options)
    {
        if (patterns.Count == 0) throw new ArgumentException("Không có mẫu tấm để xuất.", nameof(patterns));
        var materials = patterns.GroupBy(pattern => pattern.Material.Trim(), StringComparer.OrdinalIgnoreCase).ToArray();
        string id = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(folder, $".publishing-{id}");
        string ready = Path.Combine(folder, $"Nest-{DateTime.Now:yyyyMMdd-HHmmss}-{id}");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>(materials.Length);
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var material in materials)
            {
                string stem = SafeFileName($"Nest-{material.Key}");
                string name = stem + ".dxf";
                for (int suffix = 2; !names.Add(name); suffix++)
                    name = $"{stem}-{suffix}.dxf";
                var batch = material.ToArray();
                DxfExportWriter.Write(batch.Select(pattern => pattern.Sheet).ToArray(), Path.Combine(staging, name),
                    options, patternLabels: batch.Select(pattern => $"{pattern.Name} · {pattern.Thickness:0.###} mm · SL {pattern.Quantity}").ToArray());
                files.Add(Path.Combine(ready, name));
            }
            Directory.Move(staging, ready);
            return files;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    public static List<string> ExportPatterns(IReadOnlyList<NestingPatternItem> patterns, SheetDefinition definition,
        string folder, DxfExportOptions options, IReadOnlySet<string>? approvedReplacements = null)
    {
        Directory.CreateDirectory(folder);
        if (options.FileLayout == DxfFileLayout.SingleFile)
        {
            string path = CombinedPath(folder, patterns);
            string temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
            try
            {
                DxfExportWriter.Write(patterns.Select(p => p.Sheet).ToArray(), temporary, options, definition.Margin,
                    patterns.Select(p => $"{p.Name}  SL {p.Quantity}").ToArray());
                File.Move(temporary, path, approvedReplacements?.Contains(path) == true);
                return new List<string> { path };
            }
            finally { File.Delete(temporary); }
        }
        if (patterns.Count > 1)
        {
            string id = Guid.NewGuid().ToString("N");
            string staging = Path.Combine(folder, $".publishing-{id}");
            string ready = Path.Combine(folder, $"Nest-{DateTime.Now:yyyyMMdd-HHmmss}-{id}");
            Directory.CreateDirectory(staging);
            try
            {
                var batch = new List<string>(patterns.Count);
                foreach (var pattern in patterns)
                {
                    string staged = PatternPath(staging, pattern);
                    if (File.Exists(staged)) throw new IOException("Tên file của hai mẫu tấm bị trùng.");
                    DxfWriter.Write(pattern.Sheet, pattern.Sheet.ToDefinition(definition), staged, options);
                    batch.Add(PatternPath(ready, pattern));
                }
                Directory.Move(staging, ready);
                return batch;
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
        }
        var files = new List<string>(patterns.Count);
        foreach (var pattern in patterns)
        {
            string path = PatternPath(folder, pattern);
            string temporaryPath = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
            var sheet = pattern.Sheet;
            var sheetDefinition = sheet.ToDefinition(definition);
            try
            {
                DxfWriter.Write(sheet, sheetDefinition, temporaryPath, options);
                File.Move(temporaryPath, path, approvedReplacements?.Contains(path) == true);
                files.Add(path);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }
        return files;
    }

    internal static string CombinedPath(string folder, IReadOnlyList<NestingPatternItem> patterns) =>
        Path.Combine(folder, SafeFileName($"Nest-{patterns[0].Material}-{patterns[0].Thickness:0.###}mm") + ".dxf");

    internal static string PatternPath(string folder, NestingPatternItem pattern)
        => Path.Combine(folder, SafeFileName(pattern.Name) + ".dxf");

    public static string SafeFileName(string name)
    {
        const string windowsInvalid = "<>:\"/\\|?*";
        char[] invalid = Path.GetInvalidFileNameChars().Concat(windowsInvalid).Distinct().ToArray();
        string safe = string.Concat(name.Select(character => Array.IndexOf(invalid, character) >= 0 ? '_' : character))
            .TrimEnd(' ', '.');
        return string.IsNullOrWhiteSpace(safe) ? "nest" : safe;
    }

    /// <summary>Xuất một DXF gộp nhiều nest hoặc từng tấm theo lựa chọn người dùng.</summary>
    public static List<string> ExportSheets(NestResult result, SheetDefinition def, string destination, DxfExportOptions options)
    {
        var files = new List<string>();
        if (options.FileLayout == DxfFileLayout.SingleFile)
        {
            string path = destination.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) ? destination : destination + ".dxf";
            DxfWriter.Write(result.Sheets, path, options, def.Margin);
            files.Add(path);
            return files;
        }

        Directory.CreateDirectory(destination);
        foreach (var sheet in result.Sheets)
        {
            string stem = Path.Combine(destination, $"tam_{sheet.Index:00}");
            DxfWriter.Write(sheet, sheet.ToDefinition(def), stem + ".dxf", options);
            files.Add(stem + ".dxf");
        }
        return files;
    }

    /// <summary>Mỗi tấm 1 file DXF. Trả về danh sách file đã ghi.</summary>
    public static List<string> ExportSheets(NestResult result, SheetDefinition def, string folder, bool labels, string prefix = "tam")
    {
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        foreach (var s in result.Sheets)
        {
            string stem = Path.Combine(folder, $"{prefix}_{s.Index:00}");
            var sheetDef = s.ToDefinition(def);
            DxfWriter.Write(s, sheetDef, stem + ".dxf", labels);
            files.Add(stem + ".dxf");
        }
        return files;
    }
}

public static class ReportBuilder
{
    private static string F(double v, string fmt = "0.##") => v.ToString(fmt, CultureInfo.InvariantCulture);

    public static string Summary(NestResult r, SheetDefinition def)
    {
        var sb = new StringBuilder();
        if (r.Sheets.Count == 1)
        {
            var sheet = r.Sheets[0].ToDefinition(def);
            sb.AppendLine($"Tấm {F(sheet.Width)} × {F(sheet.Height)} mm, lề {F(sheet.Margin)}, khe hở {F(sheet.Spacing)}");
        }
        else if (r.Sheets.Count > 1)
        {
            int sizeKinds = r.Sheets.Select(s => F(s.Width) + "×" + F(s.Height)).Distinct().Count();
            var constraints = r.Sheets.Select(s => (Margin: s.Margin ?? def.Margin, Spacing: s.Spacing ?? def.Spacing))
                .Distinct().ToArray();
            sb.AppendLine(constraints.Length == 1
                ? $"Kết quả dùng {sizeKinds} loại khổ tấm, lề {F(constraints[0].Margin)}, khe hở {F(constraints[0].Spacing)}"
                : $"Kết quả dùng {sizeKinds} loại khổ tấm với lề và khe hở theo từng tấm.");
        }
        else
            sb.AppendLine($"Khổ tham chiếu {F(def.Width)} × {F(def.Height)} mm, lề {F(def.Margin)}, khe hở {F(def.Spacing)}");
        sb.AppendLine($"Số tấm: {r.Sheets.Count}, hiệu suất chung {r.Utilization:P1}");
        foreach (var s in r.Sheets)
            if (!string.IsNullOrWhiteSpace(s.Material))
            {
                string thickness = F(s.Thickness, "0.###");
                sb.AppendLine($"Tấm {s.Index}: {s.Material} · {thickness} mm · {s.StockName} · {F(s.Width)} × {F(s.Height)} mm");
            }
        if (r.Strategy.Length > 0) sb.AppendLine($"Phương án: {r.Strategy}");
        if (r.Unplaced.Count > 0) sb.AppendLine($"Part còn chưa xếp: {r.Unplaced.Count} dòng (xem số lượng cụ thể trong ghi chú)");
        return sb.ToString().TrimEnd();
    }
}
