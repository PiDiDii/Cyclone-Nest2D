using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CycloneNest2D.Core;

public sealed record DrawingGroup(int Id, Bbox Bounds, List<Seg> Segments, List<DxfTextEntity> Texts,
    IReadOnlyDictionary<string, DxfLayerColor> Colors, string? ContourIssue);

public sealed class DrawingLabel
{
    public string Name { get; set; } = "";
    public string Material { get; set; } = "";
    public string Thickness { get; set; } = "";
    public string Quantity { get; set; } = "";
    public string SourceText { get; init; } = "";
    internal string Layer = "";
    public int? GroupId { get; set; }
    public bool Include { get; set; }
    public bool NeedsReview => Note.Length > 0;
    public bool HasBlockingIssue => Issue.Length > 0;
    public bool HasWarning => Warning.Length > 0;
    public string Note { get; internal set; } = "";
    internal string Issue { get; set; } = "";
    internal string Warning { get; set; } = "";
    public double X { get; init; }
    public double Y { get; init; }
    internal double Bottom;
    internal double Height;
    internal HashSet<string> Keys = new();
    public bool Parse(out double thickness, out int quantity)
    {
        bool t = double.TryParse(Thickness.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out thickness);
        bool q = int.TryParse(Quantity, out quantity);
        return t && double.IsFinite(thickness) && thickness > 0 && q && quantity > 0 &&
            !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Material);
    }
}

public sealed record CombinedDrawing(List<DrawingLabel> Labels, List<DrawingGroup> Groups, IReadOnlyList<string> Warnings, double UnitScale)
{
    private static readonly DxfReadOptions Defaults = new();
    private const string LabelLayer = "DXF_INFO";
    private const string MarkTextLayer = "TEXT_MARK";
    public static bool MarkLayer(string name) =>
        name.Equals("IV_MARK_THROUGH", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(MarkTextLayer, StringComparison.OrdinalIgnoreCase);
    public static bool CutLayer(string name) => !MarkLayer(name) && !name.Equals("GBV_Label", StringComparison.OrdinalIgnoreCase)
        && !Defaults.ExcludeKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));
    private sealed class Cluster(Shape shape)
    {
        public Bbox Box = shape.Bounds();
        public List<Shape> Shapes = [shape];
    }

    public static CombinedDrawing Read(string path)
    {
        var raw = DxfReader.ReadRaw(path);
        var labels = new List<DrawingLabel>();
        var annotations = new List<DxfTextEntity>();
        foreach (var text in raw.Texts.OrderByDescending(t => t.AnchorY).ThenBy(t => t.AnchorX))
        {
            bool metadata = false;
            if (IsLayer(text.Layer, LabelLayer) && HasLayerColor(raw.LayerColors, LabelLayer, 3, 0x00FF00))
            {
                foreach (string line in Regex.Split(text.Content, @"\\P|\r?\n"))
                {
                    var fields = line.Split(':', 2);
                    if (fields.Length != 2) continue;
                    string key = Regex.Replace(fields[0].ToUpperInvariant().Replace('Đ', 'D').Normalize(NormalizationForm.FormD), @"[\p{M}\s_]", "");
                    if (key is not ("PARTNUMBER" or "DODAY" or "SOLUONG" or "VATLIEU")) continue;
                    metadata = true;
                    double h = Math.Max(0.01, text.Height);
                    var candidates = labels.Where(l => !l.Keys.Contains(key) &&
                            Math.Abs(l.X - text.AnchorX) <= 5 * Math.Max(l.Height, h) &&
                            Math.Abs(l.Bottom - text.AnchorY) <= 3 * h)
                        .Select(l => (Label: l, Distance:
                            Math.Pow((l.X - text.AnchorX) / (5 * Math.Max(l.Height, h)), 2) +
                            Math.Pow((l.Bottom - text.AnchorY) / (3 * h), 2)))
                        .OrderBy(candidate => candidate.Distance)
                        .ToArray();
                    var label = candidates.Length > 0 &&
                        (candidates.Length == 1 || candidates[1].Distance - candidates[0].Distance > 1e-9)
                            ? candidates[0].Label : null;
                    if (label == null)
                    {
                        label = new DrawingLabel { X = text.AnchorX, Y = text.AnchorY, Height = h, Layer = text.Layer };
                        labels.Add(label);
                    }
                    label.Bottom = text.AnchorY;
                    if (!label.Keys.Add(key)) label.Issue = "Trùng trường trên nhãn";
                    string value = fields[1].Trim();
                    switch (key)
                    {
                        case "PARTNUMBER": label.Name = value; break;
                        case "VATLIEU": label.Material = value; break;
                        case "DODAY": label.Thickness = Regex.Replace(value, @"\s*mm$", "", RegexOptions.IgnoreCase); break;
                        case "SOLUONG": label.Quantity = value; break;
                    }
                }
            }
            if (!metadata) annotations.Add(text);
        }
        if (labels.Count == 0)
            throw new InvalidDataException("Không tìm thấy nhãn chi tiết trên layer DXF_INFO màu xanh lá.");

        // Row headings carry only stock information. Part identifiers on the same
        // annotation layer belong to the import table, not to the cut geometry.
        var headers = labels.Where(l => l.Keys.SetEquals(["DODAY", "VATLIEU"])).ToList();
        var headerLayers = headers.Select(h => h.Layer).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inlineTexts = annotations.Where(t => headerLayers.Contains(t.Layer) && InlineCode.IsMatch(t.Content.Trim())).ToList();
        bool rowLayout = inlineTexts.Count > 0;
        labels.RemoveAll(headers.Contains);
        if (rowLayout)
        {
            var identifiers = inlineTexts.ToHashSet();
            annotations.RemoveAll(identifiers.Contains);
        }

        double scale = raw.UnitScale ?? 1;
        double tolerance = 0.02 / scale;
        var clusters = new List<Cluster>();
        foreach (var shape in raw.Shapes.OrderBy(s => s.Bounds().MinX))
        {
            var cluster = new Cluster(shape);
            // Repeat when the combined box now encloses a hole or an engraving.
            bool joined;
            do
            {
                joined = false;
                for (int i = clusters.Count - 1; i >= 0; i--)
                {
                    var other = clusters[i];
                    if (other.Box.MaxX + tolerance < cluster.Box.MinX || cluster.Box.MaxX + tolerance < other.Box.MinX ||
                        other.Box.MaxY + tolerance < cluster.Box.MinY || cluster.Box.MaxY + tolerance < other.Box.MinY) continue;
                    cluster.Box.Add(other.Box);
                    if (other.Shapes.Count > cluster.Shapes.Count)
                        (cluster.Shapes, other.Shapes) = (other.Shapes, cluster.Shapes);
                    cluster.Shapes.AddRange(other.Shapes);
                    clusters.RemoveAt(i);
                    joined = true;
                }
            } while (joined);
            clusters.Add(cluster);
        }
        var groups = new List<DrawingGroup>();
        var outlines = new Dictionary<int, LoopSet>();
        int skippedShapes = 0;
        foreach (var cluster in clusters.OrderByDescending(c => c.Box.MinY).ThenBy(c => c.Box.MinX))
        {
            var b = cluster.Box;
            var move = new Mat(scale, 0, 0, scale, -b.MinX * scale, -b.MinY * scale);
            var segments = new List<Seg>();
            foreach (var shape in cluster.Shapes)
            {
                int before = segments.Count;
                if (move.Transform(shape) is { } local) DxfReader.AppendSegments(local, segments);
                if (segments.Count == before) skippedShapes++;
            }
            if (segments.Count == 0) continue;
            var texts = annotations.Where(t => t.AnchorX >= b.MinX && t.AnchorX <= b.MaxX && t.AnchorY >= b.MinY && t.AnchorY <= b.MaxY)
                .Select(t => t with { X = (t.X - b.MinX) * scale, Y = (t.Y - b.MinY) * scale,
                    AlignmentX = (t.AlignmentX - b.MinX) * scale, AlignmentY = (t.AlignmentY - b.MinY) * scale,
                    Height = t.Height * scale, Width = t.Width * scale }).ToList();
            var cut = segments.Where(s => CutLayer(s.Layer)).ToList();
            var loops = cut.Count == 0 ? null : ShapeOps.Build(new DxfShape("DXF", cut, 1, new Dictionary<string, int>(), [], 0));
            string? issue = loops is { Reliable: true, OuterContours: 1 } ? null : "Kiểm tra đường biên hoặc layer";
            if (loops is { OuterContours: > 1 }) issue = "Nhiều biên ngoài trong cùng hình";
            groups.Add(new DrawingGroup(groups.Count + 1, b, segments, texts, raw.LayerColors, issue));
            if (loops != null) outlines[groups.Count] = loops;
        }
        // Label baselines identify the row. Resolve nearby geometry by the
        // nearest geometry bounds rather than assigning one label to each
        // overlapping tolerance window.
        var matchesByLabel = new Dictionary<DrawingLabel, List<(DrawingGroup Group, double Distance)>>();
        foreach (var group in groups)
        {
            var b = group.Bounds;
            var below = labels.Where(l => l.Y <= b.MinY + l.Height).OrderByDescending(l => l.Y).ToList();
            if (below.Count == 0) continue;
            var matches = below.Where(l => below[0].Y - l.Y <= l.Height &&
                l.X >= b.MinX - 4 * l.Height && l.X <= b.MaxX + l.Height).ToList();
            foreach (var label in matches)
            {
                double horizontalDistance = label.X < b.MinX ? b.MinX - label.X
                    : label.X > b.MaxX ? label.X - b.MaxX : 0;
                double verticalDistance = label.Y < b.MinY ? b.MinY - label.Y
                    : label.Y > b.MaxY ? label.Y - b.MaxY : 0;
                double distance = Math.Sqrt(horizontalDistance * horizontalDistance + verticalDistance * verticalDistance);
                if (!matchesByLabel.TryGetValue(label, out var candidates))
                    matchesByLabel[label] = candidates = [];
                candidates.Add((group, distance));
            }
        }
        var ambiguous = new HashSet<DrawingLabel>();
        foreach (var (label, candidates) in matchesByLabel)
        {
            double bestDistance = candidates.Min(candidate => candidate.Distance);
            var nearest = candidates.Where(candidate => Math.Abs(candidate.Distance - bestDistance) <= 1e-9).ToArray();
            if (nearest.Length != 1 || label.GroupId != null)
            {
                ambiguous.Add(label);
                continue;
            }
            label.GroupId = nearest[0].Group.Id;
        }
        foreach (var collision in labels.Where(l => l.GroupId.HasValue)
                     .GroupBy(l => l.GroupId).Where(g => g.Count() > 1))
            ambiguous.UnionWith(collision);
        if (!rowLayout) MatchUnassignedMetadataLabels(labels, groups);
        if (rowLayout)
            MatchRowLabels(headers, inlineTexts, groups, labels, ambiguous, raw.Warnings, outlines, scale);
        var markWarnings = CollectMarkWarnings(raw.Texts, groups, labels, outlines, scale, raw.LayerColors);
        var duplicateNames = labels.GroupBy(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var label in labels)
        {
            if (ambiguous.Contains(label))
            {
                label.GroupId = null;
                label.Issue = "Ghép hình không duy nhất. Hãy đối chiếu toàn cảnh.";
            }
            else if (label.GroupId == null) label.Issue = "Chưa ghép hình";
            else if (!label.Parse(out _, out _)) label.Issue = "Kiểm tra thông tin nhãn";
            else if (label.Issue.Length == 0) label.Issue = groups[label.GroupId.Value - 1].ContourIssue ?? "";
            if (duplicateNames.Contains(label.Name.Trim()))
                label.Issue = label.Issue.Length == 0 ? "Trùng mã chi tiết" : $"{label.Issue} · Trùng mã chi tiết";
            label.Warning = markWarnings.GetValueOrDefault(label, "");
            label.Note = string.Join(" · ", new[] { label.Issue, label.Warning }.Where(note => note.Length > 0));
            label.Include = label.Issue.Length == 0;
        }
        if (skippedShapes > 0) raw.Warnings.Add($"{skippedShapes} đối tượng hình học không tạo được đường biên khi tách.");
        return new CombinedDrawing(labels, groups, raw.Warnings, scale);
    }

    private static bool IsLayer(string actual, string expected) =>
        actual.Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool HasLayerColor(IReadOnlyDictionary<string, DxfLayerColor> colors,
        string layer, short aci, int rgb) =>
        colors.TryGetValue(layer, out var color) &&
        (color.TrueColor is int trueColor ? trueColor == rgb : color.Aci == aci);

    private static Dictionary<DrawingLabel, string> CollectMarkWarnings(
        IReadOnlyList<DxfTextEntity> allTexts, List<DrawingGroup> groups, List<DrawingLabel> labels,
        IReadOnlyDictionary<int, LoopSet> outlines, double scale,
        IReadOnlyDictionary<string, DxfLayerColor> colors)
    {
        var warnings = new Dictionary<DrawingLabel, string>();
        var marks = allTexts.Where(text => IsLayer(text.Layer, MarkTextLayer)).ToArray();
        bool redLayer = HasLayerColor(colors, MarkTextLayer, 1, 0xFF0000);

        foreach (var label in labels.Where(label => label.GroupId is int groupId && groupId >= 1 && groupId <= groups.Count))
        {
            var group = groups[label.GroupId!.Value - 1];
            var marksInBounds = marks.Where(text => IsWithinBounds(text.AnchorX, text.AnchorY, group.Bounds))
                .ToArray();
            var marksWithMatchingCode = marks.Where(text =>
                TextCode(text.Content).Equals(label.Name.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            var groupMarks = marksInBounds.Concat(marksWithMatchingCode).Distinct().ToArray();
            var messages = new List<string>();
            if (groupMarks.Length == 0)
                messages.Add("Thiếu mã khắc trên layer TEXT_MARK");
            else
            {
                if (!redLayer) messages.Add("Layer TEXT_MARK không có màu đỏ");
                if (marksInBounds.Length > 0 && marksInBounds.All(mark =>
                        !TextCode(mark.Content).Equals(label.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
                    messages.Add("Mã khắc không khớp mã chi tiết");
                if (groupMarks.Length > 1) messages.Add("Có nhiều mã khắc trong một chi tiết");
                if (outlines.TryGetValue(group.Id, out var outline) &&
                    outline.Reliable && outline.OuterContours == 1)
                {
                    if (groupMarks.Any(mark => !outline.ContainsMaterial(
                            (mark.AnchorX - group.Bounds.MinX) * scale,
                            (mark.AnchorY - group.Bounds.MinY) * scale)))
                        messages.Add("Có mã khắc nằm ngoài biên dạng kín");
                }
                else messages.Add("Chưa kiểm tra được vị trí mã khắc do biên dạng cần rà soát");
            }
            if (messages.Count > 0) warnings[label] = string.Join(" · ", messages);
        }

        return warnings;
    }

    private static string TextCode(string text) => Regex.Replace(text.Trim(), @"\s+", " ");

    private static bool IsWithinBounds(double x, double y, Bbox bounds) =>
        x >= bounds.MinX && x <= bounds.MaxX && y >= bounds.MinY && y <= bounds.MaxY;

    private static void MatchUnassignedMetadataLabels(List<DrawingLabel> labels, List<DrawingGroup> groups)
    {
        var bands = new List<List<DrawingGroup>>();
        double top = double.NegativeInfinity;
        foreach (var group in groups.OrderBy(g => g.Bounds.MinY))
        {
            if (bands.Count == 0 || group.Bounds.MinY > top)
            {
                bands.Add([]);
                top = group.Bounds.MaxY;
            }
            bands[^1].Add(group);
            top = Math.Max(top, group.Bounds.MaxY);
        }

        foreach (var band in bands)
        {
            double bottom = band.Min(g => g.Bounds.MinY);
            double upper = band.Max(g => g.Bounds.MaxY);
            double bandHeight = upper - bottom;
            var available = band.Where(g => labels.All(l => l.GroupId != g.Id)).ToArray();
            var candidates = labels.Where(l => l.GroupId == null && l.Parse(out _, out _) &&
                    l.Y <= upper + l.Height && Math.Max(0, bottom - l.Y) <= 2 * bandHeight + 4 * l.Height)
                .Select(l => (Label: l, Groups: available.Where(g =>
                    l.X >= g.Bounds.MinX - 4 * l.Height && l.X <= g.Bounds.MaxX + l.Height).ToArray()))
                .Where(candidate => candidate.Groups.Length == 1)
                .ToArray();
            foreach (var candidate in candidates)
            {
                var group = candidate.Groups[0];
                if (candidates.Count(other => other.Groups[0].Id == group.Id) == 1)
                    candidate.Label.GroupId = group.Id;
            }
        }
    }

    private static readonly Regex InlineCode = new(@"^(?<name>.+?)\s+-\s+(?<qty>[0-9]+)$");

    private static void MatchRowLabels(List<DrawingLabel> headers, List<DxfTextEntity> texts, List<DrawingGroup> groups,
        List<DrawingLabel> labels, HashSet<DrawingLabel> ambiguous, List<string> warnings,
        Dictionary<int, LoopSet> outlines, double scale)
    {
        // Parts in one horizontal band can have very different heights. A band
        // ends only where a horizontal line can pass between all its outlines.
        var bands = new List<List<DrawingGroup>>();
        double top = double.NegativeInfinity;
        foreach (var group in groups.OrderBy(g => g.Bounds.MinY))
        {
            if (bands.Count == 0 || group.Bounds.MinY > top)
            {
                bands.Add([]);
                top = group.Bounds.MaxY;
            }
            bands[^1].Add(group);
            top = Math.Max(top, group.Bounds.MaxY);
        }
        var stock = new Dictionary<int, DrawingLabel>();
        foreach (var band in bands)
        {
            double left = band.Min(g => g.Bounds.MinX);
            double bottom = band.Min(g => g.Bounds.MinY), upper = band.Max(g => g.Bounds.MaxY);
            var candidates = headers.Where(h => h.X < left && (h.Y + h.Bottom) / 2 >= bottom &&
                (h.Y + h.Bottom) / 2 <= upper).ToArray();
            if (candidates.Length == 1 && !candidates[0].NeedsReview)
                foreach (var group in band) stock[group.Id] = candidates[0];
        }
        foreach (var text in texts)
        {
            string source = text.Content.Trim();
            var match = InlineCode.Match(source);
            var row = new DrawingLabel { Name = match.Success ? match.Groups["name"].Value : source,
                SourceText = source, Quantity = match.Groups["qty"].Value, X = text.AnchorX, Y = text.AnchorY };
            var owners = groups.Where(g => row.X >= g.Bounds.MinX && row.X <= g.Bounds.MaxX &&
                row.Y >= g.Bounds.MinY && row.Y <= g.Bounds.MaxY).ToList();
            if (owners.Count == 1)
            {
                row.GroupId = owners[0].Id;
                var bounds = owners[0].Bounds;
                if (outlines.TryGetValue(owners[0].Id, out var outline) && outline.Reliable &&
                    !outline.ContainsInsideOutline((row.X - bounds.MinX) * scale, (row.Y - bounds.MinY) * scale))
                    row.Note = "Nhãn nằm ngoài biên dạng";
                if (stock.TryGetValue(owners[0].Id, out var header))
                {
                    row.Material = header.Material;
                    row.Thickness = header.Thickness;
                }
            }
            labels.Add(row);
        }
        foreach (var collision in labels.Where(l => l.GroupId.HasValue).GroupBy(l => l.GroupId).Where(g => g.Count() > 1))
            ambiguous.UnionWith(collision);
        foreach (var group in groups.Where(g => labels.All(l => l.GroupId != g.Id)))
        {
            stock.TryGetValue(group.Id, out var header);
            labels.Add(new DrawingLabel { GroupId = group.Id, Material = header?.Material ?? "",
                Thickness = header?.Thickness ?? "", X = group.Bounds.MinX, Y = group.Bounds.MinY });
        }
        foreach (var header in headers.Except(stock.Values))
            warnings.Add($"Không ghép duy nhất được hàng {header.Material} · {header.Thickness} mm.");
    }
}
