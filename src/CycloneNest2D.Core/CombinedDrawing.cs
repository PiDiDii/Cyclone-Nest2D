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
    public int? GroupId { get; set; }
    public bool Include { get; set; }
    public bool NeedsReview => Note.Length > 0;
    public string Note { get; internal set; } = "";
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
    public static bool MarkLayer(string name) => name.Equals("IV_MARK_THROUGH", StringComparison.OrdinalIgnoreCase);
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
            foreach (string line in Regex.Split(text.Content, @"\\P|\r?\n"))
            {
                var fields = line.Split(':', 2);
                if (fields.Length != 2) continue;
                string key = Regex.Replace(fields[0].ToUpperInvariant().Replace('Đ', 'D').Normalize(NormalizationForm.FormD), @"[\p{M}\s_]", "");
                if (key is not ("PARTNUMBER" or "DODAY" or "SOLUONG" or "VATLIEU")) continue;
                metadata = true;
                double h = Math.Max(0.01, text.Height);
                var label = labels.LastOrDefault(l => Math.Abs(l.X - text.AnchorX) <= h &&
                    Math.Abs(l.Bottom - text.AnchorY) <= 3 * h);
                if (label == null)
                {
                    label = new DrawingLabel { X = text.AnchorX, Y = text.AnchorY, Height = h };
                    labels.Add(label);
                }
                label.Bottom = text.AnchorY;
                if (!label.Keys.Add(key)) label.Note = "Trùng trường trên nhãn";
                string value = fields[1].Trim();
                switch (key)
                {
                    case "PARTNUMBER": label.Name = value; break;
                    case "VATLIEU": label.Material = value; break;
                    case "DODAY": label.Thickness = Regex.Replace(value, @"\s*mm$", "", RegexOptions.IgnoreCase); break;
                    case "SOLUONG": label.Quantity = value; break;
                }
            }
            if (!metadata) annotations.Add(text);
        }
        if (labels.Count == 0) throw new InvalidDataException("Không tìm thấy nhãn chi tiết dạng TEXT hoặc MTEXT.");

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
            var loops = cut.Count == 0 ? null : ShapeOps.Build(new DxfShape("DXF", cut, 1, new Dictionary<string, int>(), [], 0));
            string? issue = loops is { Reliable: true, OpenChains: 0 } ? null : "Kiểm tra đường biên hoặc layer";
            if (loops is { OuterContours: > 1 }) issue = "Nhiều biên ngoài trong cùng hình";
            groups.Add(new DrawingGroup(groups.Count + 1, b, segments, texts, raw.LayerColors, issue));
        }
        // Label baselines identify the row. Rank by horizontal overlap with
        // the label's insertion point, allowing a small drafting offset.
        var ambiguous = new HashSet<DrawingLabel>();
        foreach (var group in groups)
        {
            var b = group.Bounds;
            var below = labels.Where(l => l.Y <= b.MinY + l.Height).OrderByDescending(l => l.Y).ToList();
            if (below.Count == 0) continue;
            var matches = below.Where(l => below[0].Y - l.Y <= l.Height &&
                l.X >= b.MinX - 4 * l.Height && l.X <= b.MaxX + l.Height).ToList();
            foreach (var label in matches)
            {
                if (matches.Count > 1 || label.GroupId != null) ambiguous.Add(label);
                label.GroupId ??= group.Id;
            }
        }
        var duplicateNames = labels.GroupBy(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var label in labels)
        {
            if (ambiguous.Contains(label))
            {
                label.GroupId = null;
                label.Note = "Ghép hình không duy nhất. Hãy đối chiếu toàn cảnh.";
            }
            else if (label.GroupId == null) label.Note = "Chưa ghép hình";
            else if (!label.Parse(out _, out _)) label.Note = "Kiểm tra thông tin nhãn";
            else if (label.Note.Length == 0) label.Note = groups[label.GroupId.Value - 1].ContourIssue ?? "";
            if (duplicateNames.Contains(label.Name.Trim()))
                label.Note = label.Note.Length == 0 ? "Trùng mã chi tiết" : $"{label.Note} · Trùng mã chi tiết";
            label.Include = label.Note.Length == 0;
        }
        if (skippedShapes > 0) raw.Warnings.Add($"{skippedShapes} đối tượng hình học không tạo được đường biên khi tách.");
        return new CombinedDrawing(labels, groups, raw.Warnings, scale);
    }
}
