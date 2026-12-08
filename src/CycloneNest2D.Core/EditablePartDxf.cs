using netDxf;
using netDxf.Entities;
using netDxf.Header;
using netDxf.Tables;
using netDxf.Units;

namespace CycloneNest2D.Core;

public static class EditablePartDxf
{
    // Only called for generated files in the project's DXF import directory.
    // Older split files advertised AC1032 but used entity/table records without
    // handles, owners or subclass markers. Modern CAD editors can reject them.
    public static bool IsLegacySplitFile(string path)
    {
        if (new FileInfo(path).Length > DxfReader.MaxFileSizeBytes) return false;
        using var reader = File.OpenText(path);
        string[] header = ["0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1032",
            "9", "$DWGCODEPAGE", "3", "UTF-8", "9", "$INSUNITS", "70", "4", "9", "$MEASUREMENT", "70", "1", "0", "ENDSEC"];
        if (header.Any(value => reader.ReadLine()?.Trim() != value)) return false;
        while (reader.ReadLine() is { } code && reader.ReadLine() is { } value)
            if (code.Trim() is "100" or "5" || value.Trim() == "BLOCKS") return false;
        return true;
    }

    public static string RepairLegacySplitFile(string path)
    {
        var raw = DxfReader.ReadRaw(path);
        var segments = new List<Seg>();
        foreach (var shape in raw.Shapes) DxfReader.AppendSegments(shape, segments);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".dxf";
        string backup = temporary + ".bak";
        try
        {
            Write(segments, raw.Texts, raw.LayerColors, temporary);
            var check = DxfReader.ReadRaw(temporary);
            if (check.Shapes.Count != segments.Count || check.Texts.Count != raw.Texts.Count)
                throw new InvalidDataException("Số đối tượng sau khi chuyển định dạng DXF không khớp.");
            if (!IsLegacySplitFile(path) || raw.SourceHash != DxfReader.ReadRaw(path).SourceHash)
                throw new IOException("DXF đã thay đổi trong lúc chuẩn bị bản chỉnh sửa.");
            File.Replace(temporary, path, backup);
            return backup;
        }
        finally { File.Delete(temporary); }
    }

    public static void Write(IEnumerable<Seg> segments, IEnumerable<DxfTextEntity> texts,
        IReadOnlyDictionary<string, DxfLayerColor> colors, string path)
    {
        var doc = new DxfDocument(DxfVersion.AutoCad2018);
        doc.DrawingVariables.InsUnits = DrawingUnits.Millimeters;
        void Add(EntityObject entity, string name)
        {
            var layer = doc.Layers.Contains(name) ? doc.Layers[name] : doc.Layers.Add(new Layer(name));
            if (colors.TryGetValue(name, out var color))
            {
                layer.Color = color.TrueColor is int rgb ? AciColor.FromTrueColor(rgb) :
                    AciColor.FromCadIndex((short)Math.Clamp(Math.Abs((int)color.Aci), 1, 255));
                layer.IsVisible = color.Aci >= 0;
            }
            entity.Layer = layer;
            doc.Entities.Add(entity);
        }
        foreach (var segment in segments)
        {
            EntityObject entity = segment switch
            {
                LineSeg l => new Line(new Vector2(l.X1, l.Y1), new Vector2(l.X2, l.Y2)),
                CircleSeg c => new Circle(new Vector2(c.Cx, c.Cy), c.R),
                ArcSeg a => new Arc(new Vector2(a.Cx, a.Cy), a.R,
                    (a.StartRad + Math.Min(0, a.SweepRad)) * 180 / Math.PI,
                    (a.StartRad + Math.Max(0, a.SweepRad)) * 180 / Math.PI),
                _ => throw new InvalidDataException("Biên dạng chưa được hỗ trợ.")
            };
            Add(entity, segment.Layer);
        }
        foreach (var t in texts)
        {
            var style = string.IsNullOrWhiteSpace(t.Style) ? TextStyle.Default :
                doc.TextStyles.Contains(t.Style) ? doc.TextStyles[t.Style] : doc.TextStyles.Add(new TextStyle(t.Style, "txt.shx"));
            if (t.Type == "MTEXT")
            {
                Add(new MText(t.Content, new Vector2(t.X, t.Y), t.Height, t.Width, style)
                {
                    Rotation = t.Rotation, AttachmentPoint = (MTextAttachmentPoint)Math.Clamp(t.Attachment, 1, 9)
                }, t.Layer);
                continue;
            }
            TextAlignment[][] alignments = [
                [TextAlignment.BaselineLeft, TextAlignment.BaselineCenter, TextAlignment.BaselineRight],
                [TextAlignment.BottomLeft, TextAlignment.BottomCenter, TextAlignment.BottomRight],
                [TextAlignment.MiddleLeft, TextAlignment.MiddleCenter, TextAlignment.MiddleRight],
                [TextAlignment.TopLeft, TextAlignment.TopCenter, TextAlignment.TopRight]];
            var alignment = t.HorizontalAlignment switch
            {
                3 => TextAlignment.Aligned, 4 => TextAlignment.Middle, 5 => TextAlignment.Fit,
                _ => alignments[Math.Clamp(t.VerticalAlignment, 0, 3)][Math.Clamp(t.HorizontalAlignment, 0, 2)]
            };
            var start = new Vector2(t.X, t.Y);
            var anchor = new Vector2(t.AnchorX, t.AnchorY);
            bool fit = alignment is TextAlignment.Aligned or TextAlignment.Fit;
            var text = new Text(t.Content, fit ? start : anchor, t.Height, style)
            {
                Alignment = alignment, Rotation = t.Rotation
            };
            if (fit && Vector2.Distance(start, anchor) > 0)
            {
                text.Width = Vector2.Distance(start, anchor);
                text.Rotation = Math.Atan2(anchor.Y - start.Y, anchor.X - start.X) * 180 / Math.PI;
            }
            Add(text, t.Layer);
        }
        if (!doc.Save(path)) throw new IOException("Không ghi được DXF để chỉnh sửa trong CAD.");
    }
}
