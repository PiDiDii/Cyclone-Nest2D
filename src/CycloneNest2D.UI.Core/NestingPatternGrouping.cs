using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed class NestingPatternItem : ObservableObject
{
    public NestingPatternItem(int number, string name, IReadOnlyList<SheetItem> sheets)
    {
        Number = number;
        Name = name;
        Sheets = sheets;
        Representative = sheets[0];
    }

    public int Number { get; }
    public string Name { get; }
    public IReadOnlyList<SheetItem> Sheets { get; }
    public SheetItem Representative { get; }
    public SheetResult Sheet => Representative.Sheet;
    public string Material => Sheet.Material;
    public double Thickness => Sheet.Thickness;
    public int Quantity => Sheets.Count;
    public int ModifiedSheetCount => Sheets.Count(item => item.Sheet.IsModified);
    public bool HasModifiedSheets => ModifiedSheetCount > 0;
    public string ModifiedLabel => ModifiedSheetCount == 1 && Quantity == 1
        ? "Đã chỉnh sửa" : $"Đã chỉnh sửa {ModifiedSheetCount}/{Quantity} tấm";
    public int Revision => Representative.Revision;

    internal void RefreshPreview()
    {
        OnPropertyChanged(nameof(Revision));
        OnPropertyChanged(nameof(Sheet));
        OnPropertyChanged(nameof(ModifiedSheetCount));
        OnPropertyChanged(nameof(HasModifiedSheets));
        OnPropertyChanged(nameof(ModifiedLabel));
    }
}

public sealed record NestingSheetGroup(string Material, double Thickness, IReadOnlyList<SheetItem> Sheets)
{
    public IReadOnlyList<NestingPatternItem> Patterns { get; init; } = Array.Empty<NestingPatternItem>();
    public double Utilization => Sheets.Sum(s => s.Sheet.Width * s.Sheet.Height) is > 0 and var area
        ? Sheets.Sum(s => s.Sheet.UsedArea) / area : 0;
    public int PatternCount => Patterns.Count;
    public string Label => $"{Material} · {Thickness:0.###} mm ({PatternCount} mẫu / {Sheets.Count} tấm)";
}

public static class NestingPatternGrouping
{
    // A sheet key holds references to the exact cut/mark signatures. Avoid
    // copying and hashing every hole on every keystroke, even for repeated parts.
    private sealed record PartKey(string Position, string Shape);

    private sealed class LayoutKey : IEquatable<LayoutKey>
    {
        private readonly string _stock;
        private readonly PartKey[] _parts;
        private readonly int _hash;

        public LayoutKey(string stock, PartKey[] parts)
        {
            _stock = stock;
            _parts = parts;
            var hash = new HashCode();
            hash.Add(stock);
            foreach (var part in parts) hash.Add(part.Position);
            _hash = hash.ToHashCode();
        }

        public override int GetHashCode() => _hash;
        public override bool Equals(object? obj) => obj is LayoutKey other && Equals(other);
        public bool Equals(LayoutKey? other) => other != null &&
            _stock == other._stock && _parts.AsSpan().SequenceEqual(other._parts);
    }

    private static readonly ConditionalWeakTable<DxfShape, string> ShapeKeys = new();
    private static readonly ConditionalWeakTable<DxfShape, string> CamShapeKeys = new();
    private static readonly ConditionalWeakTable<Placement, PartKey> PartKeys = new();

    private sealed class CachedLayout
    {
        private Placement[] _placements = [];
        private LayoutKey? _signature;

        public LayoutKey GetSignature(SheetResult sheet)
        {
            lock (this)
            {
                if (_signature == null || !_placements.SequenceEqual(sheet.Placements, ReferenceEqualityComparer.Instance))
                {
                    _signature = Signature(sheet);
                    _placements = sheet.Placements.ToArray();
                }
                return _signature;
            }
        }
    }

    // Stock dimensions and machining settings are init-only. Position changes
    // replace placement records, including when an edit is undone.
    private static readonly ConditionalWeakTable<SheetResult, CachedLayout> Layouts = new();

    public static IReadOnlyList<NestingPatternItem> Group(IEnumerable<SheetItem> sheets, int firstNumber = 1)
    {
        var groups = sheets.GroupBy(item => Layouts.GetOrCreateValue(item.Sheet).GetSignature(item.Sheet))
            .Select(group => group.ToList())
            .ToList();

        return groups.Select((group, index) =>
        {
            var sheet = group[0].Sheet;
            string material = string.IsNullOrWhiteSpace(sheet.Material) ? "Chưa phân loại" : sheet.Material.Trim();
            int number = firstNumber + index;
            string name = $"{number.ToString("0000", CultureInfo.InvariantCulture)}-{material} " +
                          $"{sheet.Thickness.ToString("0.###", CultureInfo.InvariantCulture)}-{group.Count}";
            return new NestingPatternItem(number, name, group);
        }).ToList();
    }

    private static LayoutKey Signature(SheetResult sheet)
    {
        var builder = new StringBuilder();
        Append(builder, (sheet.Material ?? "").Trim().ToUpperInvariant());
        Append(builder, Math.Round(sheet.Thickness, 4));
        Append(builder, sheet.Width);
        Append(builder, sheet.Height);
        Append(builder, sheet.Margin is { } margin ? Format(margin) : "");
        Append(builder, sheet.Spacing is { } spacing ? Format(spacing) : "");

        var placements = sheet.Placements.Select(part => PartKeys.GetValue(part, PlacementSignature))
            .OrderBy(key => key.Position, StringComparer.Ordinal)
            .ThenBy(key => key.Shape, StringComparer.Ordinal).ToArray();
        return new LayoutKey(builder.ToString(), placements);
    }

    // The sidebar can group identical geometry regardless of source ordering.
    // A CAM start fraction also depends on the original traversal of each loop.
    internal static string CamLayoutKey(SheetResult sheet, SheetDefinition definition)
    {
        var builder = new StringBuilder("cam1");
        Append(builder, (sheet.Material ?? "").Trim().ToUpperInvariant());
        Append(builder, sheet.Thickness);
        Append(builder, sheet.Width);
        Append(builder, sheet.Height);
        Append(builder, sheet.Margin ?? definition.Margin);
        Append(builder, sheet.Spacing ?? definition.Spacing);
        var parts = sheet.Placements.Select(p => (
            Position: PartKeys.GetValue(p, PlacementSignature).Position,
            Geometry: CamShapeKeyFor(p.Shape)));
        foreach (var part in parts.OrderBy(p => p.Position, StringComparer.Ordinal)
                                  .ThenBy(p => p.Geometry, StringComparer.Ordinal))
        {
            Append(builder, part.Position);
            Append(builder, part.Geometry);
        }
        return Digest(builder);
    }

    internal static string CamShapeKeyFor(DxfShape? shape) =>
        shape == null ? "" : CamShapeKeys.GetValue(shape, CamShapeKey);

    private static string CamShapeKey(DxfShape shape)
    {
        var builder = new StringBuilder();
        Append(builder, shape.UnitScale);
        foreach (var segment in shape.Segments) Append(builder, SegmentSignature(segment));
        foreach (var segment in shape.MarkSegments) Append(builder, "Mark:" + SegmentSignature(segment));
        Append(builder, JsonSerializer.Serialize(shape.Texts));
        Append(builder, JsonSerializer.Serialize(shape.MarkTexts));
        return Digest(builder);
    }

    private static string Digest(StringBuilder builder) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));

    private static PartKey PlacementSignature(Placement placement)
    {
        var builder = new StringBuilder();
        Append(builder, placement.PartName.Trim().ToUpperInvariant());
        Append(builder, placement.X);
        Append(builder, placement.Y);
        Append(builder, placement.Width);
        Append(builder, placement.Height);
        Append(builder, placement.Rotated ? "1" : "0");
        Append(builder, placement.AngleDeg);
        Append(builder, placement.Shape?.Name ?? "");
        return new PartKey(builder.ToString(),
            placement.Shape is { } shape ? ShapeKeys.GetValue(shape, ShapeSignature) : "");
    }

    private static string ShapeSignature(DxfShape shape)
    {
        var builder = new StringBuilder();
        Append(builder, shape.UnitScale);
        foreach (var segment in shape.Segments.Select(SegmentSignature).OrderBy(value => value, StringComparer.Ordinal))
            Append(builder, segment);
        foreach (var text in shape.Texts.Select(value => value.ToString()).OrderBy(value => value, StringComparer.Ordinal))
            Append(builder, text);
        foreach (var segment in shape.MarkSegments.Select(SegmentSignature).OrderBy(value => value, StringComparer.Ordinal))
            Append(builder, "Mark:" + segment);
        foreach (var text in shape.MarkTexts.Select(value => value.ToString()).OrderBy(value => value, StringComparer.Ordinal))
            Append(builder, "Mark:" + text);
        return builder.ToString();
    }

    private static string SegmentSignature(Seg segment) => segment switch
    {
        LineSeg line => $"L|{line.Layer}|{Format(line.X1)}|{Format(line.Y1)}|{Format(line.X2)}|{Format(line.Y2)}",
        CircleSeg circle => $"C|{circle.Layer}|{Format(circle.Cx)}|{Format(circle.Cy)}|{Format(circle.R)}",
        ArcSeg arc => $"A|{arc.Layer}|{Format(arc.Cx)}|{Format(arc.Cy)}|{Format(arc.R)}|{Format(arc.StartRad)}|{Format(arc.SweepRad)}",
        _ => segment.ToString() ?? segment.GetType().Name
    };

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static void Append(StringBuilder builder, double value) => Append(builder, Format(value));

    private static void Append(StringBuilder builder, string value) =>
        builder.Append(value.Length).Append(':').Append(value).Append(';');
}
