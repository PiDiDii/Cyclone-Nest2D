using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CycloneNest2D.Core;

public sealed record DrawingGroup(int Id, Bbox Bounds, List<Seg> Segments, List<DxfTextEntity> Texts,
    IReadOnlyDictionary<string, DxfLayerColor> Colors, string? ContourIssue)
{
    // Same local millimetres as Segments. Bounds and label anchors are in source units.
    public IReadOnlyList<(double X, double Y)> IssuePoints { get; init; } = [];
    public string ContourWarning { get; init; } = "";
}

public sealed class DrawingLabel : INotifyPropertyChanged
{
    public string Name { get; set; } = "";
    public string Material { get; set; } = "";
    public string Thickness { get; set; } = "";
    public string Quantity { get; set; } = "";
    public string SourceText { get; init; } = "";
    public bool HasSourceLabel { get; init; } = true;
    public int? GroupId { get; set; }
    public bool Include { get; set; }
    public bool NeedsReview => Note.Length > 0;
    public bool HasBlockingIssue { get; private set; }
    public bool HasWarning { get; private set; }
    public bool HasLabelIssue { get; private set; }
    public string Note { get; private set; } = "";
    internal bool Ambiguous;
    internal int? OutsideGroupId;
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void SetReview(string note, bool blocked, bool warning, bool labelIssue)
    {
        if (Note == note && blocked == HasBlockingIssue && warning == HasWarning && labelIssue == HasLabelIssue) return;
        (Note, HasBlockingIssue, HasWarning, HasLabelIssue) = (note, blocked, warning, labelIssue);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Note)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NeedsReview)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasBlockingIssue)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasWarning)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasLabelIssue)));
    }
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

public sealed partial record CombinedDrawing(List<DrawingLabel> Labels, List<DrawingGroup> Groups, IReadOnlyList<string> Warnings, double UnitScale)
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
        bool greenInfo = HasLayerColor(raw.LayerColors, LabelLayer, 3, 0x00FF00);
        foreach (var text in raw.Texts.OrderByDescending(t => t.AnchorY).ThenBy(t => t.AnchorX))
        {
            bool metadata = false;
            if (greenInfo && IsLayer(text.Layer, LabelLayer))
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
                        label = new DrawingLabel { X = text.AnchorX, Y = text.AnchorY, Height = h };
                        labels.Add(label);
                    }
                    label.Bottom = text.AnchorY;
                    label.Keys.Add(key);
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
        // Row headings carry only stock information. Part identifiers on the same
        // annotation layer belong to the import table, not to the cut geometry.
        var headers = labels.Where(l => l.Keys.SetEquals(["DODAY", "VATLIEU"])).ToList();
        var inline = new List<DrawingLabel>();
        if (greenInfo && (headers.Count > 0 || !labels.Any(l => l.Keys.Contains("PARTNUMBER") || l.Keys.Contains("SOLUONG"))))
        {
            annotations.RemoveAll(text =>
            {
                if (!IsLayer(text.Layer, LabelLayer)) return false;
                string source = text.Content.Trim();
                var match = InlineCode.Match(source);
                if (!match.Success) return false;
                inline.Add(new DrawingLabel { Name = match.Groups["name"].Value, SourceText = source,
                    Quantity = match.Groups["qty"].Value, X = text.AnchorX, Y = text.AnchorY });
                return true;
            });
        }
        if (labels.Count == 0 && inline.Count == 0)
            throw new InvalidDataException("Không tìm thấy nhãn chi tiết trên layer DXF_INFO màu xanh lá.");
        bool rowLayout = inline.Count > 0;
        labels.RemoveAll(headers.Contains);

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
            var group = InspectGroup(groups.Count + 1, b, segments, texts, raw.LayerColors, cut, out var loops);
            groups.Add(group);
            // Resolve anchors while the current outline is available. This avoids
            // retaining every tessellated hole until all groups have been scanned.
            foreach (var row in inline)
            {
                if (row.X < b.MinX || row.X > b.MaxX || row.Y < b.MinY || row.Y > b.MaxY) continue;
                if (row.GroupId != null) { row.Ambiguous = true; continue; }
                row.GroupId = group.Id;
                if (loops is { Reliable: true } &&
                    !loops.ContainsInsideOutline((row.X - b.MinX) * scale, (row.Y - b.MinY) * scale))
                    row.OutsideGroupId = group.Id;
            }
        }
        var ambiguous = new HashSet<DrawingLabel>();
        if (labels.Count > 0) MatchMetadataLabels(labels, groups, ambiguous);
        if (!rowLayout) MatchUnassignedMetadataLabels(labels, groups);
        else MatchRowLabels(headers, inline, groups, labels, ambiguous, raw.Warnings);
        foreach (var label in ambiguous)
        {
            label.GroupId = null;
            label.Ambiguous = true;
        }
        if (skippedShapes > 0) raw.Warnings.Add($"{skippedShapes} đối tượng hình học không tạo được đường biên khi tách.");
        var drawing = new CombinedDrawing(labels, groups, raw.Warnings, scale);
        drawing.Revalidate();
        foreach (var label in labels) label.Include = !label.HasBlockingIssue;
        return drawing;
    }

    private static void MatchMetadataLabels(List<DrawingLabel> labels, List<DrawingGroup> groups,
        HashSet<DrawingLabel> ambiguous)
    {
        // Label baselines identify the row. Resolve nearby geometry by the
        // nearest geometry bounds rather than assigning one label to each
        // overlapping tolerance window.
        var matchesByLabel = new Dictionary<DrawingLabel, List<(DrawingGroup Group, double Distance)>>();
        foreach (var group in groups)
        {
            var b = group.Bounds;
            var below = labels.Where(l => l.Y <= b.MinY + l.Height);
            var top = below.MaxBy(l => l.Y);
            if (top == null) continue;
            var matches = below.Where(l => top.Y - l.Y <= l.Height &&
                l.X >= b.MinX - 4 * l.Height && l.X <= b.MaxX + l.Height);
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
    }

    private static bool IsLayer(string actual, string expected) =>
        actual.Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool HasLayerColor(IReadOnlyDictionary<string, DxfLayerColor> colors,
        string layer, short aci, int rgb) =>
        colors.TryGetValue(layer, out var color) &&
        (color.TrueColor is int trueColor ? trueColor == rgb : color.Aci == aci);

    // A row ends where a horizontal line can pass between all its outlines.
    private static List<List<DrawingGroup>> HorizontalBands(List<DrawingGroup> groups)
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

        return bands;
    }

    private static void MatchUnassignedMetadataLabels(List<DrawingLabel> labels, List<DrawingGroup> groups)
    {
        foreach (var band in HorizontalBands(groups))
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

    private static void MatchRowLabels(List<DrawingLabel> headers, List<DrawingLabel> inline, List<DrawingGroup> groups,
        List<DrawingLabel> labels, HashSet<DrawingLabel> ambiguous, List<string> warnings)
    {
        var bands = HorizontalBands(groups).Select(band => (Groups: band,
            Left: band.Min(g => g.Bounds.MinX), Bottom: band.Min(g => g.Bounds.MinY),
            Top: band.Max(g => g.Bounds.MaxY))).ToArray();
        var stock = new Dictionary<int, DrawingLabel>();
        // A two-line heading can be taller than the parts beside it. Match its
        // full vertical span, but never guess between rows or competing headings.
        var matches = new List<DrawingLabel>[bands.Length];
        for (int i = 0; i < bands.Length; i++) matches[i] = [];
        var conflicts = new HashSet<DrawingLabel>();
        foreach (var header in headers)
        {
            int hits = 0;
            for (int i = 0; i < bands.Length; i++)
            {
                var band = bands[i];
                if (header.X >= band.Left || header.Y < band.Bottom || header.Bottom > band.Top) continue;
                matches[i].Add(header);
                if (++hits > 1) conflicts.Add(header);
            }
        }
        for (int i = 0; i < bands.Length; i++)
        {
            if (matches[i].Count != 1 || conflicts.Contains(matches[i][0])) continue;
            var header = matches[i][0];

            // A single heading beside the top row can describe the entire drawing.
            // Never propagate stock past conflicting or incomplete headings.
            bool shared = headers.Count == 1 && i == bands.Length - 1 && labels.Count == 0;
            foreach (var group in shared ? groups : bands[i].Groups) stock[group.Id] = header;
        }
        foreach (var row in inline)
        {
            if (row.Ambiguous)
            {
                row.GroupId = null;
                ambiguous.Add(row);
            }
            else if (row.GroupId is int id && stock.TryGetValue(id, out var header))
            {
                row.Material = header.Material;
                row.Thickness = header.Thickness;
            }
            labels.Add(row);
        }
        foreach (var collision in labels.Where(l => l.GroupId.HasValue).GroupBy(l => l.GroupId).Where(g => g.Count() > 1))
            ambiguous.UnionWith(collision);
        var assigned = labels.Select(l => l.GroupId).ToHashSet();
        foreach (var group in groups.Where(g => !assigned.Contains(g.Id)))
        {
            stock.TryGetValue(group.Id, out var header);
            labels.Add(new DrawingLabel { GroupId = group.Id, HasSourceLabel = false, Material = header?.Material ?? "",
                Thickness = header?.Thickness ?? "", X = group.Bounds.MinX, Y = group.Bounds.MinY });
        }
        foreach (var header in headers.Except(stock.Values))
            warnings.Add($"Không ghép duy nhất được hàng {header.Material} · {header.Thickness} mm.");
    }
}
