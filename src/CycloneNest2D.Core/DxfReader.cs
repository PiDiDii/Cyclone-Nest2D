using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CycloneNest2D.Core;

public sealed class DxfReadOptions
{
    /// <summary>mm trên 1 đơn vị bản vẽ. null = đọc từ $INSUNITS (không khai báo thì giả định mm).</summary>
    public double? UnitScale { get; set; }

    /// <summary>Nếu đặt: chỉ lấy các layer này (không phân biệt hoa thường), bỏ qua mọi quy tắc tự nhận.</summary>
    public HashSet<string>? IncludeLayers { get; set; }
    public HashSet<string>? AttachLayers { get; set; }

    /// <summary>Geometry trên layer có tên chứa từ khóa này bị loại; TEXT/MTEXT được xử lý độc lập.</summary>
    public List<string> ExcludeKeywords { get; } = new()
    {
        "CENTER", "TANGENT", "DIM", "TEXT", "NOTE", "DEFPOINTS", "HIDDEN", "CONSTRUCTION", "UNCONSUMED", "BEND"
    };

    public int DefaultQuantity { get; set; } = 1;
}

/// <summary>Một chi tiết đọc từ file DXF, đã đưa về mm và dời góc dưới-trái của hộp bao về (0,0).</summary>
public sealed class DxfPart
{
    public string FileName { get; init; } = "";
    public string Name { get; set; } = "";
    public int Quantity { get; init; } = 1;
    public double? NominalThickness { get; init; }
    public string MaterialTag { get; init; } = "";
    public string SourceHash { get; init; } = "";
    public bool CanRotate { get; init; } = true;
    public double Width => Geometry.Width;
    public double Height => Geometry.Height;
    public double UnitScale { get; init; } = 1;
    public string UnitSource { get; init; } = "";

    /// <summary>Hình học thật (mm, góc dưới-trái hộp bao ở (0,0)) để nesting và xuất DXF.</summary>
    public DxfShape Geometry { get; init; } = null!;

    public IReadOnlyList<string> SizingLayers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> OutputLayers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ExcludedLayers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> TextOnlyLayers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public PartDefinition ToDefinition() => new(Name, Width, Height, Quantity, CanRotate, Geometry);
}

/// <summary>Kết quả đọc thô: hình học theo đơn vị gốc của bản vẽ, chưa lọc layer.</summary>
public sealed record DxfRaw(List<Shape> Shapes, double? UnitScale, string UnitText, List<string> Warnings, int Approximated)
{
    public string SourceHash { get; internal init; } = "";
    public List<DxfTextEntity> Texts { get; init; } = new();
    public IReadOnlyDictionary<string, DxfLayerColor> LayerColors { get; init; } =
        new Dictionary<string, DxfLayerColor>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Đọc DXF ASCII (R12 đến 2018+) mà không cần thư viện ngoài.
/// Hỗ trợ: LINE, CIRCLE, ARC, LWPOLYLINE (kể cả cung bulge), POLYLINE/VERTEX, ELLIPSE, SPLINE (NURBS), INSERT (block lồng nhau, mảng).
/// </summary>
public static partial class DxfReader
{
    public const long MaxFileSizeBytes = 32L * 1024 * 1024;
    public const int MaxLines = 1_200_000;
    public const int MaxGroupCodePairs = 500_000;
    public const int MaxExpandedEntities = 250_000;
    public const int MaxInsertInstances = 50_000;
    public const int MaxPolylinePoints = 50_000;
    public const int MaxSplineControlPoints = 4_096;
    public const int MaxSplineDegree = 16;
    public const int MaxSplineKnots = MaxSplineControlPoints + MaxSplineDegree + 1;
    public const int MaxEllipseSegments = 100_000;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---------- API chính ----------

    public static DxfPart Read(string path, DxfReadOptions? options = null) =>
        FromRaw(path, ReadRaw(path), options);

    public static DxfPart FromRaw(string path, DxfRaw raw, DxfReadOptions? options = null)
    {
        options ??= new DxfReadOptions();
        var warnings = new List<string>(raw.Warnings);

        // 1) Phân loại layer
        var present = raw.Shapes.Select(s => s.Layer).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        List<string> output, excluded;
        if (options.IncludeLayers != null)
        {
            var included = new HashSet<string>(options.IncludeLayers, StringComparer.OrdinalIgnoreCase);
            output = present.Where(included.Contains).ToList();
            excluded = present.Except(output, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var want in options.IncludeLayers)
                if (!present.Contains(want, StringComparer.OrdinalIgnoreCase))
                    warnings.Add($"Layer '{want}' không có trong file.");
        }
        else
        {
            excluded = present.Where(l => options.ExcludeKeywords.Any(k => l.Contains(k, StringComparison.OrdinalIgnoreCase))).ToList();
            output = present.Except(excluded, StringComparer.OrdinalIgnoreCase).ToList();
        }

        if (output.Count == 0)
            throw new InvalidDataException(present.Count == 0
                ? "File không có hình học nào đọc được (LINE/ARC/CIRCLE/POLYLINE/SPLINE...)."
                : $"Không có layer Cut chứa hình học ({string.Join(", ", present)}).");

        // 2) Layer quyết định kích thước: Inventor có IV_OUTER_PROFILE thì chỉ lấy biên ngoài.
        var sizing = output.Where(l => l.Contains("OUTER_PROFILE", StringComparison.OrdinalIgnoreCase)).ToList();
        if (sizing.Count == 0) sizing = output;

        var outSet = new HashSet<string>(output, StringComparer.OrdinalIgnoreCase);
        var sizeSet = new HashSet<string>(sizing, StringComparer.OrdinalIgnoreCase);

        var sizeBox = Bbox.Empty;
        foreach (var s in raw.Shapes)
            if (sizeSet.Contains(s.Layer)) s.Extend(ref sizeBox);

        if (sizeBox.IsEmpty || sizeBox.Width <= 0 || sizeBox.Height <= 0)
            throw new InvalidDataException("Hộp bao của chi tiết có kích thước bằng 0 (chỉ có 1 đường thẳng hoặc điểm?).");

        // 3) Hình ở layer ngoài layer kích thước mà nằm ngoài biên chi tiết (ghi chú vẽ nhầm layer...) bị loại khỏi file xuất,
        //    vì hộp bao không còn khớp với kích thước nesting.
        double boxTol = 1e-6 * Math.Max(sizeBox.Width, sizeBox.Height);
        var droppedLayers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        bool InsideSizeBox(Shape s) => sizeSet.Contains(s.Layer) || sizeBox.Contains(s.Bounds(), boxTol);
        foreach (var s in raw.Shapes)
            if (outSet.Contains(s.Layer) && !InsideSizeBox(s)) droppedLayers.Add(s.Layer);
        foreach (var l in droppedLayers)
            warnings.Add($"Layer '{l}' có hình nằm ngoài biên chi tiết: đã loại phần đó khỏi file xuất.");

        // 4) Đơn vị
        double scale;
        string unitSource;
        if (options.UnitScale is { } us) { scale = us; unitSource = "chỉ định thủ công"; }
        else if (raw.UnitScale is { } hs) { scale = hs; unitSource = $"$INSUNITS = {raw.UnitText}"; }
        else
        {
            scale = 1.0;
            unitSource = "không khai báo đơn vị, giả định mm";
            warnings.Add("Bản vẽ không khai báo đơn vị ($INSUNITS); đang giả định đơn vị là mm.");
        }

        double w = sizeBox.Width * scale;
        double h = sizeBox.Height * scale;
        if (Math.Max(w, h) < 5)
            warnings.Add($"Kích thước rất nhỏ ({w:0.###} x {h:0.###} mm): kiểm tra lại đơn vị (có thể bản vẽ đang là m hoặc inch).");
        else if (Math.Max(w, h) > 12000)
            warnings.Add($"Kích thước rất lớn ({w:0.###} x {h:0.###} mm): kiểm tra lại đơn vị (có thể bản vẽ đang là micron).");

        // 5) Chuẩn hóa: đổi sang mm, dời góc hộp bao về (0,0), chỉ giữ hình được xuất, rồi đổi sang LINE/ARC/CIRCLE
        var norm = new Mat(scale, 0, 0, scale, -sizeBox.MinX * scale, -sizeBox.MinY * scale);
        var segs = new List<Seg>(raw.Shapes.Count);
        var marks = new List<Seg>();
        var attach = options.AttachLayers == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(options.AttachLayers, StringComparer.OrdinalIgnoreCase);
        attach.ExceptWith(outSet);
        foreach (var s in raw.Shapes)
        {
            if (outSet.Contains(s.Layer) && InsideSizeBox(s))
            {
                if (norm.Transform(s) is { } cut) AppendSegments(cut, segs);
            }
            else if (attach.Contains(s.Layer))
            {
                if (norm.Transform(s) is { } mark) AppendSegments(mark, marks);
            }
        }

        var layerCounts = raw.Shapes.GroupBy(s => s.Layer, StringComparer.OrdinalIgnoreCase)
                                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var group in raw.Texts.GroupBy(text => text.Layer, StringComparer.OrdinalIgnoreCase))
            layerCounts.TryAdd(group.Key, group.Count());
        var textOnlyLayers = layerCounts.Keys.Except(present, StringComparer.OrdinalIgnoreCase).ToList();
        var (name, qty, noRot, thickness, materialTag) = ParseFileMetadata(Path.GetFileNameWithoutExtension(path), options.DefaultQuantity);
        var texts = raw.Texts.Where(text =>
        {
            var x = text.AnchorX;
            var y = text.AnchorY;
            return x >= sizeBox.MinX - boxTol && x <= sizeBox.MaxX + boxTol &&
                   y >= sizeBox.MinY - boxTol && y <= sizeBox.MaxY + boxTol;
        }).Select(text =>
        {
            var point = norm.Apply(text.X, text.Y);
            double? alignmentX = null, alignmentY = null;
            if (text.AlignmentX is { } sourceX && text.AlignmentY is { } sourceY)
            {
                var alignment = norm.Apply(sourceX, sourceY);
                alignmentX = alignment.X;
                alignmentY = alignment.Y;
            }
            return text with
            {
                X = point.X,
                Y = point.Y,
                Height = text.Height * scale,
                Width = text.Width * scale,
                AlignmentX = alignmentX,
                AlignmentY = alignmentY
            };
        }).ToList();
        var markTexts = texts.Where(text => attach.Contains(text.Layer)).ToList();
        var geometry = new DxfShape(name, segs, scale, layerCounts, warnings, raw.Approximated, raw.LayerColors, texts, marks, markTexts);
        var loops = texts.Count > markTexts.Count ? ShapeOps.Build(geometry) : null;
        var innerTexts = texts.Where(text => loops != null && !attach.Contains(text.Layer) &&
            ShapeOps.ContainsInnerContour(loops, text.AnchorX, text.AnchorY)).ToList();
        if (innerTexts.Count > 0)
        {
            int textCount = innerTexts.Count(text => text.Type == "TEXT");
            int mtextCount = innerTexts.Count(text => text.Type == "MTEXT");
            string warning = $"Phát hiện {textCount} TEXT và {mtextCount} MTEXT nằm trong biên dạng trong; các đối tượng này không được dùng làm đường cắt.";
            warnings.Add(warning);
            geometry.Warnings.Add(warning);
        }

        return new DxfPart
        {
            FileName = path,
            Name = name,
            Quantity = qty,
            CanRotate = !noRot,
            Geometry = geometry,
            NominalThickness = thickness,
            MaterialTag = materialTag,
            SourceHash = raw.SourceHash,
            UnitScale = scale,
            UnitSource = unitSource,
            SizingLayers = sizing,
            OutputLayers = output,
            ExcludedLayers = excluded,
            TextOnlyLayers = textOnlyLayers,
            Warnings = warnings
        };
    }

    internal static void AppendSegments(Shape s, List<Seg> dst)
    {
        const double deg = Math.PI / 180.0;
        switch (s)
        {
            case LineShape l:
                dst.Add(new LineSeg(l.X1, l.Y1, l.X2, l.Y2, l.Layer));
                break;
            case CircleShape c:
                dst.Add(new CircleSeg(c.Cx, c.Cy, c.R, c.Layer));
                break;
            case ArcShape a:
                dst.Add(new ArcSeg(a.Cx, a.Cy, a.R, a.StartDeg * deg, a.SweepDeg * deg, a.Layer));
                break;
            case PolyShape p:
                for (int i = 0; i + 1 < p.Pts.Length; i++)
                    dst.Add(new LineSeg(p.Pts[i].X, p.Pts[i].Y, p.Pts[i + 1].X, p.Pts[i + 1].Y, p.Layer));
                if (p.Closed && p.Pts.Length > 2)
                    dst.Add(new LineSeg(p.Pts[^1].X, p.Pts[^1].Y, p.Pts[0].X, p.Pts[0].Y, p.Layer));
                break;
        }
    }

    /// <summary>
    /// Tên file -> (tên, số lượng, cấm xoay). Quy ước: "Ten_x5.dxf" = 5 cái, hậu tố "_norot" = không cho xoay (vân thớ).
    /// Ví dụ "Gia_do_A_x12_norot".
    /// </summary>
    public static (string Name, int Quantity, bool NoRotate) ParseFileName(string baseName, int defaultQty = 1)
    {
        var (name, quantity, noRotate, _, _) = ParseFileMetadata(baseName, defaultQty);
        return (name, quantity, noRotate);
    }

    public static (string Name, int Quantity, bool NoRotate, double? Thickness, string MaterialTag) ParseFileMetadata(string baseName, int defaultQty = 1)
    {
        string s = baseName.Trim();
        bool noRot = false;

        var m = Regex.Match(s, @"^(?<n>.+?)[_\- ]norot$", RegexOptions.IgnoreCase);
        if (m.Success) { noRot = true; s = m.Groups["n"].Value; }

        int qty = defaultQty;
        m = Regex.Match(s, @"^(?<n>.+?)[_\- ][xX](?<q>\d+)$");
        if (m.Success && int.TryParse(m.Groups["q"].Value, out int q) && q > 0)
        {
            qty = q;
            s = m.Groups["n"].Value;
        }

        // norot có thể đứng trước _xN
        m = Regex.Match(s, @"^(?<n>.+?)[_\- ]norot$", RegexOptions.IgnoreCase);
        if (m.Success) { noRot = true; s = m.Groups["n"].Value; }

        var tagged = Regex.Match(s, @"^T(?<t>[0-9]+(?:[.,][0-9]+)?)_Q(?<q>[0-9]+)(?:_+(?<tail>.*)|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (tagged.Success &&
            double.TryParse(tagged.Groups["t"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out double thickness) &&
            double.IsFinite(thickness) && thickness > 0 &&
            int.TryParse(tagged.Groups["q"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int taggedQuantity) &&
            taggedQuantity > 0)
            return (s, taggedQuantity, noRot, thickness, tagged.Groups["tail"].Value);

        return (s.Length == 0 ? baseName : s, qty, noRot, null, "");
    }

    // ---------- Đọc thô ----------

    public static DxfRaw ReadRaw(string path)
    {
        bool dwg = Path.GetExtension(path).Equals(".dwg", StringComparison.OrdinalIgnoreCase);
        var doc = dwg ? LoadDwg(path) : Load(path);
        var b = new Builder(doc);
        b.Walk(doc.Entities, Mat.Identity, null, 0);
        if (dwg && b.Warnings.Count > 0)
            throw new InvalidDataException("Không thể xác minh toàn bộ hình học DWG. " + string.Join(" ", b.Warnings));

        var (scale, text) = UnitsFromHeader(doc.Header);
        var warnings = b.Warnings.Concat(doc.Notices).ToList();
        foreach (var kv in b.Unsupported.OrderBy(k => k.Key))
            warnings.Add($"Bỏ qua {kv.Value} đối tượng {kv.Key} (chưa hỗ trợ).");
        return new DxfRaw(b.Shapes, scale, text, warnings, b.Approximated)
        {
            Texts = b.Texts,
            SourceHash = doc.SourceHash,
            LayerColors = doc.LayerColors
        };
    }

    private static (double? Scale, string Text) UnitsFromHeader(Dictionary<string, string> h)
    {
        if (h.TryGetValue("$INSUNITS", out var v) && int.TryParse(v, NumberStyles.Integer, Inv, out int u))
        {
            switch (u)
            {
                case 1: return (25.4, "1 (inch)");
                case 2: return (304.8, "2 (feet)");
                case 4: return (1.0, "4 (mm)");
                case 5: return (10.0, "5 (cm)");
                case 6: return (1000.0, "6 (m)");
                case 9: return (0.0254, "9 (mil)");
                case 10: return (914.4, "10 (yard)");
                case 14: return (100.0, "14 (dm)");
            }
        }
        return (null, "");
    }

    // ---------- Phân tích cấu trúc file ----------

    private sealed class RawEntity
    {
        public string Type = "";
        public readonly List<(int Code, string Value)> Data = new();
        public readonly List<RawEntity> Vertices = new();

        public string? Str(int code)
        {
            foreach (var d in Data) if (d.Code == code) return d.Value;
            return null;
        }

        public double Dbl(int code, double def = 0)
        {
            var s = Str(code);
            return s != null && double.TryParse(s, NumberStyles.Float, Inv, out var v) && double.IsFinite(v) ? v : def;
        }

        public int Int(int code, int def = 0)
        {
            var s = Str(code);
            return s != null && int.TryParse(s, NumberStyles.Integer, Inv, out var v) ? v : def;
        }

        public double NormalZ => Dbl(230, 1);
    }

    private sealed class BlockDef
    {
        public double Bx, By;
        public readonly List<RawEntity> Entities = new();
    }

    private sealed class Doc
    {
        public required string SourceHash { get; init; }
        public readonly HashSet<string> Notices = new();
        public readonly Dictionary<string, string> Header = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<RawEntity> Entities = new();
        public readonly Dictionary<string, BlockDef> Blocks = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, DxfLayerColor> LayerColors = new(StringComparer.OrdinalIgnoreCase);
    }

    private static string DecodeDxfText(byte[] bytes)
    {
        string? declaredCodePage = ReadDxfCodePage(bytes);
        if (declaredCodePage == null)
        {
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
        }

        string codePage = declaredCodePage.Trim();
        if (codePage.Equals("UTF-8", StringComparison.OrdinalIgnoreCase) ||
            codePage.Equals("UTF8", StringComparison.OrdinalIgnoreCase))
            return new UTF8Encoding(false).GetString(bytes);

        int? numericCodePage = GetNumericCodePage(codePage);
        if (numericCodePage is { } number)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            try { return Encoding.GetEncoding(number).GetString(bytes); }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"DXF khai báo code page không được hỗ trợ: '{codePage}'.", ex);
            }
        }

        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(codePage).GetString(bytes);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"DXF khai báo code page không được hỗ trợ: '{codePage}'.", ex);
        }
    }

    private static int? GetNumericCodePage(string codePage)
    {
        string normalized = codePage.Trim().ToUpperInvariant().Replace('-', '_');
        string? number = null;
        if (normalized.StartsWith("ANSI_", StringComparison.Ordinal))
            number = normalized["ANSI_".Length..];
        else if (normalized.StartsWith("DOS", StringComparison.Ordinal))
            number = normalized["DOS".Length..];
        else if (normalized.StartsWith("IBM", StringComparison.Ordinal))
            number = normalized["IBM".Length..];
        if (number != null && int.TryParse(number, NumberStyles.None, Inv, out int parsed))
            return parsed;

        return normalized switch
        {
            "SHIFT_JIS" or "SHIFTJIS" => 932,
            "GB2312" => 936,
            "KSC5601" or "KOREAN" => 949,
            "CHINESEBIG5" => 950,
            "JOHAB" => 1361,
            "MACINTOSH" => 10000,
            _ => null
        };
    }

    private static string? ReadDxfCodePage(byte[] bytes)
    {
        int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        using var stream = new MemoryStream(bytes, offset, bytes.Length - offset, writable: false);
        using var reader = new StreamReader(stream, Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
        bool expectSectionName = false;
        bool inHeader = false;
        string? variable = null;

        while (reader.ReadLine() is { } codeLine)
        {
            if (string.IsNullOrWhiteSpace(codeLine)) continue;
            string? value = reader.ReadLine();
            if (value == null) break;
            codeLine = codeLine.Trim().TrimStart('\uFEFF');
            if (!int.TryParse(codeLine, NumberStyles.Integer, Inv, out int code)) continue;
            value = value.Trim();

            if (code == 0 && value.Equals("SECTION", StringComparison.OrdinalIgnoreCase))
            {
                expectSectionName = true;
                continue;
            }
            if (expectSectionName)
            {
                inHeader = code == 2 && value.Equals("HEADER", StringComparison.OrdinalIgnoreCase);
                expectSectionName = false;
                variable = null;
                continue;
            }
            if (!inHeader) continue;
            if (code == 0 && value.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase)) break;
            if (code == 9)
            {
                variable = value;
                continue;
            }
            if (code == 3 && string.Equals(variable, "$DWGCODEPAGE", StringComparison.OrdinalIgnoreCase))
                return value;
            variable = null;
        }

        return null;
    }

    private static Doc Load(string path)
    {
        var fileInfo = new FileInfo(path);
        if (fileInfo.Length > MaxFileSizeBytes)
            throw new InvalidDataException($"DXF vượt giới hạn {MaxFileSizeBytes / (1024 * 1024)} MB.");

        var bytes = File.ReadAllBytes(path);
        if (bytes.LongLength > MaxFileSizeBytes)
            throw new InvalidDataException($"DXF vượt giới hạn {MaxFileSizeBytes / (1024 * 1024)} MB.");
        if (bytes.Length >= 18 && Encoding.ASCII.GetString(bytes, 0, 18) == "AutoCAD Binary DXF")
            throw new NotSupportedException("File DXF dạng nhị phân (binary). Hãy lưu lại dạng ASCII (trong ZWCAD/Inventor chọn DXF thường).");

        string text = DecodeDxfText(bytes);
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];

        int lineCount = 1;
        foreach (char character in text)
            if (character == '\n' && ++lineCount > MaxLines)
                throw new InvalidDataException($"DXF vượt giới hạn {MaxLines:N0} dòng.");

        var lines = text.Split('\n');

        // Bước 1: tách thành các bản ghi bắt đầu bằng group code 0
        var recs = new List<RawEntity>();
        RawEntity? cur = null;
        int groupCodePairs = 0;
        for (int i = 0; i + 1 < lines.Length;)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                i++;
                continue;
            }
            if (++groupCodePairs > MaxGroupCodePairs)
                throw new InvalidDataException($"DXF vượt giới hạn {MaxGroupCodePairs:N0} cặp group code.");
            if (!int.TryParse(lines[i].Trim(), NumberStyles.Integer, Inv, out int code))
            {
                throw new InvalidDataException($"File DXF lỗi cấu trúc ở dòng {i + 1}: '{lines[i].Trim()}'.");
            }

            string val = code is 1 or 3 && cur?.Type is "TEXT" or "MTEXT"
                ? lines[i + 1].TrimEnd('\r')
                : lines[i + 1].Trim();
            i += 2;
            if (code == 0)
            {
                cur = new RawEntity { Type = val };
                recs.Add(cur);
                if (val == "EOF") break;
            }
            else cur?.Data.Add((code, val));
        }

        if (recs.Count == 0) throw new InvalidDataException("Không phải file DXF hợp lệ.");

        // Bước 2: gom theo SECTION
        var doc = new Doc { SourceHash = Convert.ToHexString(SHA256.HashData(bytes)) };
        string? section = null;
        BlockDef? block = null;
        RawEntity? poly = null;

        foreach (var r in recs)
        {
            switch (r.Type)
            {
                case "SECTION":
                    section = r.Str(2);
                    if (section == "HEADER")
                    {
                        string? var = null;
                        foreach (var (code, val) in r.Data)
                        {
                            if (code == 9) var = val;
                            else if (var != null && !doc.Header.ContainsKey(var)) doc.Header[var] = val;
                        }
                    }
                    break;
                case "ENDSEC": section = null; block = null; poly = null; break;
                case "BLOCK":
                    if (section == "BLOCKS")
                    {
                        block = new BlockDef { Bx = r.Dbl(10), By = r.Dbl(20) };
                        string? bn = r.Str(2);
                        if (bn != null) doc.Blocks[bn] = block;
                    }
                    poly = null;
                    break;
                case "ENDBLK": block = null; poly = null; break;
                case "LAYER" when section == "TABLES":
                    {
                        string? name = r.Str(2);
                        if (name != null)
                        {
                            int aci = r.Int(62, 7);
                        if (aci == int.MinValue || Math.Abs(aci) is < 1 or > 255) aci = 7;
                            int trueColor = r.Int(420, -1);
                            doc.LayerColors[name] = new DxfLayerColor((short)aci,
                                trueColor is >= 0 and <= 0xFFFFFF ? trueColor : null);
                        }
                        break;
                    }
                case "EOF": break;
                default:
                    if (section == "ENTITIES" || (section == "BLOCKS" && block != null))
                    {
                        var list = section == "ENTITIES" ? doc.Entities : block!.Entities;
                        if (r.Type == "VERTEX" && poly != null) poly.Vertices.Add(r);
                        else if (r.Type == "SEQEND") poly = null;
                        else
                        {
                            list.Add(r);
                            poly = r.Type == "POLYLINE" ? r : null;
                        }
                    }
                    break;
            }
        }

        return doc;
    }

    // ---------- Chuyển entity thành hình ----------

    private static readonly HashSet<string> WarnTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "SOLID", "3DFACE", "TRACE", "MLINE", "REGION", "3DSOLID", "BODY", "XLINE", "RAY", "SURFACE", "MESH"
    };

    private sealed class Builder
    {
        private readonly Doc _doc;
        public readonly List<Shape> Shapes = new();
        public readonly List<DxfTextEntity> Texts = new();
        public readonly HashSet<string> Warnings = new();
        public readonly Dictionary<string, int> Unsupported = new();
        private int _expandedEntityCount;
        private int _insertInstanceCount;

        /// <summary>Số ellipse/spline phải xấp xỉ bằng nhiều đoạn thẳng.</summary>
        public int Approximated { get; private set; }

        public Builder(Doc doc) => _doc = doc;

        private void Add(Shape? s)
        {
            if (s != null) Shapes.Add(s);
        }

        public void Walk(List<RawEntity> ents, Mat m, string? inheritLayer, int depth)
        {
            foreach (var e in ents)
            {
                if (++_expandedEntityCount > MaxExpandedEntities)
                    throw new InvalidDataException($"DXF vượt giới hạn {MaxExpandedEntities:N0} entity sau khi mở rộng block.");

                string layer = e.Str(8) ?? "0";
                if (layer == "0" && inheritLayer != null) layer = inheritLayer;

                switch (e.Type)
                {
                    case "LINE":
                        Add(m.Transform(new LineShape(layer, e.Dbl(10), e.Dbl(20), e.Dbl(11), e.Dbl(21))));
                        break;

                    case "CIRCLE":
                        {
                            var mm = e.NormalZ < 0 ? m * Mat.MirrorX : m;
                            double r = e.Dbl(40);
                            if (r > 0) Add(mm.Transform(new CircleShape(layer, e.Dbl(10), e.Dbl(20), r)));
                            break;
                        }

                    case "ARC":
                        {
                            var mm = e.NormalZ < 0 ? m * Mat.MirrorX : m;
                            double r = e.Dbl(40);
                            double st = e.Dbl(50), en = e.Dbl(51);
                            double sweep = Mat.Norm360(en - st);
                            if (sweep <= 1e-12) sweep = 360;
                            if (r > 0) Add(mm.Transform(new ArcShape(layer, e.Dbl(10), e.Dbl(20), r, Mat.Norm360(st), sweep)));
                            break;
                        }

                    case "LWPOLYLINE":
                        {
                            var mm = e.NormalZ < 0 ? m * Mat.MirrorX : m;
                            var pts = new List<(double X, double Y, double B)>();
                            foreach (var (code, val) in e.Data)
                            {
                                switch (code)
                                {
                                    case 10:
                                        if (pts.Count >= MaxPolylinePoints)
                                            throw new InvalidDataException($"DXF vượt giới hạn {MaxPolylinePoints:N0} điểm trên một polyline.");
                                        pts.Add((P(val), 0, 0));
                                        break;
                                    case 20: if (pts.Count > 0) pts[^1] = (pts[^1].X, P(val), pts[^1].B); break;
                                    case 42: if (pts.Count > 0) pts[^1] = (pts[^1].X, pts[^1].Y, P(val)); break;
                                }
                            }
                            EmitPolyline(pts, (e.Int(70) & 1) != 0, layer, mm);
                            break;
                        }

                    case "POLYLINE":
                        {
                            int pf = e.Int(70);
                            if ((pf & (16 | 64)) != 0)
                            {
                                Warnings.Add("Bỏ qua POLYLINE dạng lưới 3D/polyface.");
                                break;
                            }
                            var mm = e.NormalZ < 0 ? m * Mat.MirrorX : m;
                            var pts = new List<(double X, double Y, double B)>();
                            foreach (var v in e.Vertices)
                            {
                                int vf = v.Int(70);
                                if ((vf & 128) != 0) continue;
                                if ((pf & 4) != 0 && (vf & 8) != 0) continue; // điểm điều khiển của spline-fit polyline
                                if (pts.Count >= MaxPolylinePoints)
                                    throw new InvalidDataException($"DXF vượt giới hạn {MaxPolylinePoints:N0} điểm trên một polyline.");
                                pts.Add((v.Dbl(10), v.Dbl(20), v.Dbl(42)));
                            }
                            EmitPolyline(pts, (pf & 1) != 0, layer, mm);
                            break;
                        }

                    case "ELLIPSE":
                        EmitEllipse(e, layer, m);
                        break;

                    case "SPLINE":
                        EmitSpline(e, layer, m);
                        break;

                    case "INSERT":
                        EmitInsert(e, layer, m, depth);
                        break;

                    case "TEXT":
                    case "MTEXT":
                        {
                            var point = m.Apply(e.Dbl(10), e.Dbl(20));
                            (double X, double Y)? alignment = e.Type == "TEXT" && (e.Str(11) != null || e.Str(21) != null)
                                ? m.Apply(e.Dbl(11), e.Dbl(21))
                                : null;
                            double rotation = e.Dbl(50);
                            double radians = rotation * Math.PI / 180;
                            double ux = Math.Cos(radians), uy = Math.Sin(radians);
                            if (e.Type == "MTEXT" && (e.Str(11) != null || e.Str(21) != null))
                            {
                                ux = e.Dbl(11, ux);
                                uy = e.Dbl(21, uy);
                            }
                            double vx = -uy, vy = ux;
                            double dirX = m.A * ux + m.B * uy;
                            double dirY = m.C * ux + m.D * uy;
                            double upX = m.A * vx + m.B * vy;
                            double upY = m.C * vx + m.D * vy;
                            string content = string.Concat(e.Data.Where(pair => pair.Code is 1 or 3).Select(pair => pair.Value));
                            if (content.Length == 0) break;
                            if (content.Contains("\\U+", StringComparison.Ordinal))
                                content = Regex.Replace(content, @"\\\\|\\U\+([0-9A-Fa-f]{4})", match => match.Groups[1].Success
                                    ? ((char)int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString()
                                    : match.Value);
                            double width = e.Dbl(41);
                            double widthScale = Math.Sqrt(dirX * dirX + dirY * dirY);
                            double heightScale = Math.Sqrt(upX * upX + upY * upY);
                            Texts.Add(new DxfTextEntity(
                                e.Type,
                                layer,
                                point.X,
                                point.Y,
                                content,
                                e.Dbl(40) * heightScale,
                                Math.Atan2(dirY, dirX) * 180 / Math.PI,
                                width * widthScale,
                                e.Int(71, 1),
                                e.Str(7) ?? "STANDARD",
                                alignment?.X,
                                alignment?.Y,
                                e.Int(72),
                                e.Int(73)));
                            break;
                        }

                    default:
                        if (WarnTypes.Contains(e.Type))
                            Unsupported[e.Type] = Unsupported.GetValueOrDefault(e.Type) + 1;
                        break;
                }
            }
        }

        private static double P(string s) =>
            double.TryParse(s, NumberStyles.Float, Inv, out var v) && double.IsFinite(v) ? v : 0;

        private void EmitInsert(RawEntity e, string layer, Mat m, int depth)
        {
            string? name = e.Str(2);
            if (name == null) return;
            if (depth >= 8) { Warnings.Add("Block lồng quá sâu (>8), bỏ qua."); return; }
            if (!_doc.Blocks.TryGetValue(name, out var blk))
            {
                Warnings.Add($"INSERT tham chiếu block không tồn tại: '{name}'.");
                return;
            }

            var mm = e.NormalZ < 0 ? m * Mat.MirrorX : m;
            double ix = e.Dbl(10), iy = e.Dbl(20);
            double sx = e.Dbl(41, 1), sy = e.Dbl(42, 1), rot = e.Dbl(50);
            int cols = Math.Max(1, e.Int(70, 1)), rows = Math.Max(1, e.Int(71, 1));
            double cs = e.Dbl(44), rs = e.Dbl(45);
            long instances = (long)cols * rows;
            if (instances > MaxInsertInstances - _insertInstanceCount)
                throw new InvalidDataException($"DXF vượt giới hạn tổng cộng {MaxInsertInstances:N0} instance INSERT.");

            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    _insertInstanceCount++;
                    var local = Mat.Translate(ix, iy) * Mat.Rotate(rot) * Mat.Translate(c * cs, r * rs)
                                * Mat.Scale(sx, sy) * Mat.Translate(-blk.Bx, -blk.By);
                    Walk(blk.Entities, mm * local, layer, depth + 1);
                }
        }

        private void EmitPolyline(List<(double X, double Y, double B)> pts, bool closed, string layer, Mat m)
        {
            int n = pts.Count;
            if (n < 2) return;

            if (!pts.Any(p => Math.Abs(p.B) > 1e-12))
            {
                Add(m.Transform(new PolyShape(layer, pts.Select(p => (p.X, p.Y)).ToArray(), closed)));
                return;
            }

            int segs = closed ? n : n - 1;
            for (int i = 0; i < segs; i++)
            {
                var p1 = pts[i];
                var p2 = pts[(i + 1) % n];
                if (Math.Abs(p1.B) < 1e-12)
                    Add(m.Transform(new LineShape(layer, p1.X, p1.Y, p2.X, p2.Y)));
                else
                    Add(m.Transform(ArcFromBulge(layer, p1.X, p1.Y, p2.X, p2.Y, p1.B)));
            }
        }

        private static Shape ArcFromBulge(string layer, double x1, double y1, double x2, double y2, double b)
        {
            double dx = x2 - x1, dy = y2 - y1;
            double c = Math.Sqrt(dx * dx + dy * dy);
            if (c < 1e-12) return new LineShape(layer, x1, y1, x2, y2);

            double ux = dx / c, uy = dy / c;
            double nx = -uy, ny = ux; // pháp tuyến bên trái hướng dây cung
            double off = (c / 2) * (1 - b * b) / (2 * b);
            double cx = (x1 + x2) / 2 + nx * off;
            double cy = (y1 + y2) / 2 + ny * off;
            double r = c * (1 + b * b) / (4 * Math.Abs(b));

            double a1 = Math.Atan2(y1 - cy, x1 - cx) * 180 / Math.PI;
            double a2 = Math.Atan2(y2 - cy, x2 - cx) * 180 / Math.PI;
            double sweep = 4 * Math.Atan(Math.Abs(b)) * 180 / Math.PI;
            double start = b > 0 ? a1 : a2; // bulge âm: đi cùng chiều kim đồng hồ từ p1 đến p2 = CCW từ p2 đến p1
            return new ArcShape(layer, cx, cy, r, Mat.Norm360(start), sweep);
        }

        private void EmitEllipse(RawEntity e, string layer, Mat m)
        {
            double cx = e.Dbl(10), cy = e.Dbl(20);
            double mx = e.Dbl(11), my = e.Dbl(21);
            double ratio = e.Dbl(40, 1);
            double t0 = e.Dbl(41, 0), t1 = e.Dbl(42, 2 * Math.PI);
            double sweep = t1 - t0;
            if (!double.IsFinite(sweep))
                throw new InvalidDataException("DXF có cung ELLIPSE với góc không hợp lệ.");
            if (sweep <= 1e-12) sweep += 2 * Math.PI;
            if (!double.IsFinite(sweep) || sweep <= 1e-12)
                throw new InvalidDataException("DXF có cung ELLIPSE với góc không hợp lệ.");
            bool full = sweep >= 2 * Math.PI - 1e-9;

            double vx = -ratio * my, vy = ratio * mx; // trục phụ
            double requestedSegments = Math.Ceiling(sweep * 180 / Math.PI / 0.5);
            if (!double.IsFinite(requestedSegments) || requestedSegments > MaxEllipseSegments)
                throw new InvalidDataException($"DXF vượt giới hạn {MaxEllipseSegments:N0} đoạn xấp xỉ cho một ELLIPSE.");
            int n = Math.Max(32, (int)requestedSegments);
            int count = full ? n : n + 1;
            var pts = new (double X, double Y)[count];
            for (int i = 0; i < count; i++)
            {
                double t = t0 + sweep * i / n;
                double ct = Math.Cos(t), st = Math.Sin(t);
                pts[i] = (cx + ct * mx + st * vx, cy + ct * my + st * vy);
            }
            Approximated++;
            Add(m.Transform(new PolyShape(layer, pts, full)));
        }

        private void EmitSpline(RawEntity e, string layer, Mat m)
        {
            int deg = e.Int(71, 3);
            if (deg > MaxSplineDegree)
                throw new InvalidDataException($"DXF vượt giới hạn bậc {MaxSplineDegree} cho SPLINE.");
            var knots = new List<double>();
            var ws = new List<double>();
            var ctrl = new List<(double X, double Y)>();
            var fit = new List<(double X, double Y)>();
            foreach (var (code, val) in e.Data)
            {
                switch (code)
                {
                    case 40:
                        if (knots.Count >= MaxSplineKnots)
                            throw new InvalidDataException($"DXF vượt giới hạn {MaxSplineKnots:N0} knot cho một SPLINE.");
                        knots.Add(P(val));
                        break;
                    case 41:
                        if (ws.Count >= MaxSplineControlPoints)
                            throw new InvalidDataException($"DXF vượt giới hạn {MaxSplineControlPoints:N0} trọng số cho một SPLINE.");
                        ws.Add(P(val));
                        break;
                    case 10:
                        if (ctrl.Count >= MaxSplineControlPoints)
                            throw new InvalidDataException($"DXF vượt giới hạn {MaxSplineControlPoints:N0} điểm điều khiển cho một SPLINE.");
                        ctrl.Add((P(val), 0));
                        break;
                    case 20: if (ctrl.Count > 0) ctrl[^1] = (ctrl[^1].X, P(val)); break;
                    case 11:
                        if (fit.Count >= MaxSplineControlPoints)
                            throw new InvalidDataException($"DXF vượt giới hạn {MaxSplineControlPoints:N0} điểm fit cho một SPLINE.");
                        fit.Add((P(val), 0));
                        break;
                    case 21: if (fit.Count > 0) fit[^1] = (fit[^1].X, P(val)); break;
                }
            }

            int n = ctrl.Count;
            bool valid = deg >= 1 && n > deg && knots.Count == n + deg + 1 && (ws.Count == 0 || ws.Count == n)
                         && knots[n] > knots[deg];
            if (valid || fit.Count >= 2 || ctrl.Count >= 2) Approximated++;
            if (valid)
            {
                var w = ws.Count == n ? ws.ToArray() : Enumerable.Repeat(1.0, n).ToArray();
                int steps = Math.Max(64, 16 * n);
                var pts = new (double X, double Y)[steps + 1];
                double u0 = knots[deg], u1 = knots[n];
                for (int i = 0; i <= steps; i++)
                    pts[i] = EvalNurbs(deg, knots, ctrl, w, u0 + (u1 - u0) * i / steps);
                Add(m.Transform(new PolyShape(layer, pts, false)));
            }
            else if (fit.Count >= 2)
            {
                Warnings.Add("SPLINE thiếu dữ liệu knot, dùng các điểm fit.");
                Add(m.Transform(new PolyShape(layer, fit.ToArray(), false)));
            }
            else if (ctrl.Count >= 2)
            {
                Warnings.Add("SPLINE không đủ dữ liệu, xấp xỉ bằng đa giác điều khiển (kích thước có thể lớn hơn thực tế).");
                Add(m.Transform(new PolyShape(layer, ctrl.ToArray(), false)));
            }
        }

        /// <summary>Cox–de Boor (The NURBS Book, A2.2), có trọng số.</summary>
        private static (double X, double Y) EvalNurbs(int p, List<double> U, List<(double X, double Y)> P, double[] W, double t)
        {
            int n = P.Count;
            int k = p;
            while (k < n - 1 && t >= U[k + 1]) k++;

            var N = new double[p + 1];
            var left = new double[p + 1];
            var right = new double[p + 1];
            N[0] = 1;
            for (int j = 1; j <= p; j++)
            {
                left[j] = t - U[k + 1 - j];
                right[j] = U[k + j] - t;
                double saved = 0;
                for (int r = 0; r < j; r++)
                {
                    double d = right[r + 1] + left[j - r];
                    double temp = d == 0 ? 0 : N[r] / d;
                    N[r] = saved + right[r + 1] * temp;
                    saved = left[j - r] * temp;
                }
                N[j] = saved;
            }

            double sx = 0, sy = 0, sw = 0;
            for (int i = 0; i <= p; i++)
            {
                int idx = k - p + i;
                double b = N[i] * W[idx];
                sx += b * P[idx].X;
                sy += b * P[idx].Y;
                sw += b;
            }
            return sw == 0 ? (P[k].X, P[k].Y) : (sx / sw, sy / sw);
        }
    }
}
