using netDxf;
using netDxf.Blocks;
using netDxf.Entities;
using netDxf.Header;
using netDxf.Tables;
using netDxf.Units;
using System.Text;

namespace CycloneNest2D.Core;

public static partial class DxfExportWriter
{
    private static void WriteModernDocument(string path, DxfExportOptions options,
        IReadOnlyDictionary<string, DxfLayerColor> layers, IReadOnlyList<BlockDefinition> definitions, EntityBuffer model,
        double drawingWidth, double drawingHeight)
    {
        var version = options.TargetVersion switch
        {
            DxfTargetVersion.AutoCAD2000 => DxfVersion.AutoCad2000,
            DxfTargetVersion.AutoCAD2007 => DxfVersion.AutoCad2007,
            DxfTargetVersion.AutoCAD2010 => DxfVersion.AutoCad2010,
            DxfTargetVersion.AutoCAD2018 => DxfVersion.AutoCad2018,
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        };
        var document = new DxfDocument(version);
        var positionedText = new List<(EntityObject Entity, EntityRecord Source)>();
        EntityObject Create(EntityRecord source)
        {
            var entity = CreateModernEntity(source, document);
            if (source.Type == "TEXT" && source.Values.Any(pair => pair.Code == 11))
                positionedText.Add((entity, source));
            return entity;
        }
        document.DrawingVariables.InsUnits = options.Units == DxfOutputUnits.Inches
            ? DrawingUnits.Inches : DrawingUnits.Millimeters;
        document.Viewport.ViewCenter = new Vector2(drawingWidth / 2, drawingHeight / 2);
        document.Viewport.ViewHeight = Math.Max(drawingHeight, drawingWidth / 1.4) * 1.12;
        document.Viewport.ViewAspectRatio = 1.4;
        var rgbLayers = new Dictionary<string, DxfLayerColor>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, color) in layers)
        {
            var layer = document.Layers.Contains(name) ? document.Layers[name] : document.Layers.Add(new Layer(name));
            if (version >= DxfVersion.AutoCad2004 && color.TrueColor is int rgb)
            {
                layer.Color = AciColor.FromTrueColor(rgb);
                rgbLayers.Add(name, color);
            }
            else layer.Color = AciColor.FromCadIndex((short)Math.Clamp(Math.Abs((int)color.Aci), 1, 255));
            layer.IsVisible = color.Aci >= 0;
        }

        foreach (var definition in definitions)
        {
            // Part blocks precede their parent nests in the shared export pass.
            var block = new Block(definition.Name);
            foreach (var record in definition.Contents.Records)
                block.Entities.Add(Create(record));
            document.Blocks.Add(block);
        }
        foreach (var record in model.Records)
            document.Entities.Add(Create(record));
        // The caller may stage a file with a .tmp suffix before publication.
        using var stream = File.Create(path);
        if (positionedText.Count == 0 && rgbLayers.Count == 0)
        {
            if (!document.Save(stream)) throw new IOException("Không ghi được file DXF.");
            return;
        }

        using var generated = new MemoryStream();
        if (!document.Save(generated)) throw new IOException("Không ghi được file DXF.");
        generated.Position = 0;
        RestoreEntityFields(generated, stream, positionedText.ToDictionary(item => item.Entity.Handle, item => item.Source), rgbLayers);
    }

    private static void RestoreEntityFields(Stream generated, Stream output, IReadOnlyDictionary<string, EntityRecord> positions,
        IReadOnlyDictionary<string, DxfLayerColor> rgbLayers)
    {
        // netDxf models TEXT with one position. Keep the original insertion and alignment
        // points in the serialized record, leaving structural handles and the encoding intact.
        using var reader = new StreamReader(generated, Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
        using var writer = new StreamWriter(output, Encoding.Latin1, leaveOpen: true) { NewLine = "\r\n" };
        string kind = "";
        EntityRecord? source = null;
        DxfLayerColor? color = null;
        while (reader.ReadLine() is { } code && reader.ReadLine() is { } value)
        {
            string field = code.Trim();
            if (field == "0")
            {
                kind = value;
                source = null;
                color = null;
            }
            if (kind == "TEXT" && field == "5") positions.TryGetValue(value.Trim(), out source);
            if (source != null && field is "10" or "20" or "11" or "21" or "50")
                value = source.String(int.Parse(field, Inv), value);
            if (kind == "LAYER" && field == "2") rgbLayers.TryGetValue(value, out color);
            // DXF group 420 uses 0x00RRGGBB. netDxf adds a color-method byte.
            if (color?.TrueColor is int rgb && field == "420") value = rgb.ToString(Inv);
            if (color != null && field == "62") value = color.Aci.ToString(Inv);
            writer.WriteLine(code);
            writer.WriteLine(value);
        }
    }

    private static EntityObject CreateModernEntity(EntityRecord record, DxfDocument document)
    {
        var point = new Vector2(record.Number(10), record.Number(20));
        var end = new Vector2(record.Number(11), record.Number(21));
        var entity = record.Type switch
        {
            "LINE" => (EntityObject)new Line(point, end),
            "ARC" => new Arc(point, record.Number(40), record.Number(50), record.Number(51)),
            "CIRCLE" => new Circle(point, record.Number(40)),
            "INSERT" => new Insert(document.Blocks[record.String(2)], point),
            "TEXT" => CreateModernText(record, document, point, end),
            "MTEXT" => new MText(string.Concat(record.Values.Where(pair => pair.Code is 1 or 3).Select(pair => pair.Value)),
                point, record.Number(40), record.Number(41), GetTextStyle(record, document))
            {
                Rotation = record.Number(50),
                AttachmentPoint = (MTextAttachmentPoint)Math.Clamp((int)record.Number(71, 1), 1, 9)
            },
            _ => throw new InvalidDataException($"Đối tượng DXF chưa được hỗ trợ: {record.Type}.")
        };
        entity.Layer = document.Layers[record.Layer];
        return entity;
    }

    private static TextStyle GetTextStyle(EntityRecord record, DxfDocument document)
    {
        string name = record.String(7);
        if (string.IsNullOrWhiteSpace(name)) return TextStyle.Default;
        return document.TextStyles.Contains(name) ? document.TextStyles[name] :
            document.TextStyles.Add(new TextStyle(name, "txt.shx"));
    }

    private static Text CreateModernText(EntityRecord record, DxfDocument document, Vector2 start, Vector2 end)
    {
        int horizontal = (int)record.Number(72), vertical = (int)record.Number(73);
        var alignment = (horizontal, vertical) switch
        {
            (3, _) => TextAlignment.Aligned,
            (4, _) => TextAlignment.Middle,
            (5, _) => TextAlignment.Fit,
            (1, 0) => TextAlignment.BaselineCenter,
            (2, 0) => TextAlignment.BaselineRight,
            (0, 1) => TextAlignment.BottomLeft,
            (1, 1) => TextAlignment.BottomCenter,
            (2, 1) => TextAlignment.BottomRight,
            (0, 2) => TextAlignment.MiddleLeft,
            (1, 2) => TextAlignment.MiddleCenter,
            (2, 2) => TextAlignment.MiddleRight,
            (0, 3) => TextAlignment.TopLeft,
            (1, 3) => TextAlignment.TopCenter,
            (2, 3) => TextAlignment.TopRight,
            _ => TextAlignment.BaselineLeft
        };
        bool fit = alignment is TextAlignment.Fit or TextAlignment.Aligned;
        var text = new Text(record.String(1), fit || alignment == TextAlignment.BaselineLeft ? start : end,
            record.Number(40), GetTextStyle(record, document))
        {
            Alignment = alignment,
            Rotation = record.Number(50)
        };
        double distance = Vector2.Distance(start, end);
        if (fit && distance > 0)
        {
            text.Width = distance;
            text.Rotation = Math.Atan2(end.Y - start.Y, end.X - start.X) * 180 / Math.PI;
        }
        return text;
    }
}
