using System.Security.Cryptography;
using System.Text;
using ACadSharp;
using ACadSharp.Blocks;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;

namespace CycloneNest2D.Core;

// Map only the model-space drawing and its reachable blocks into the same input as the
// ASCII reader. Units, block placement, bulges, curves, layers and Cut/Mark then share one path.
public static partial class DxfReader
{
    private static Doc LoadDwg(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > MaxFileSizeBytes)
            throw new InvalidDataException($"DWG vượt giới hạn {MaxFileSizeBytes / (1024 * 1024)} MB.");
        if (file.Length < 64) throw new InvalidDataException("Tệp DWG thiếu dữ liệu.");
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        var version = Encoding.ASCII.GetString(bytes, 0, 6);
        if (version is not ("AC1014" or "AC1015" or "AC1018" or "AC1021" or "AC1024" or "AC1027" or "AC1032"))
            throw new NotSupportedException("Tệp không phải DWG hợp lệ hoặc phiên bản DWG chưa được hỗ trợ.");

        var doc = new Doc { SourceHash = Convert.ToHexString(SHA256.HashData(bytes)) };
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            using var stream = new MemoryStream(bytes, writable: false);
            var options = new DwgReaderConfiguration
            {
                Failsafe = false, KeepUnknownEntities = true, ReadSummaryInfo = false
            };
            string? error = null;
            var drawing = DwgReader.Read(stream, options, (_, e) =>
            {
                if (e.NotificationType == NotificationType.Error) error ??= e.Message;
                else if (e.NotificationType != NotificationType.None && doc.Notices.Count < 12)
                    doc.Notices.Add("DWG: " + e.Message);
            });
            if (error != null) throw new InvalidDataException("Lỗi đọc DWG: " + error);
            doc.Header["$INSUNITS"] = ((int)drawing.Header.InsUnits).ToString(Inv);
            if (drawing.Header.InsUnits != 0 && UnitsFromHeader(doc.Header).Scale == null)
                throw new NotSupportedException($"Chưa hỗ trợ đơn vị DWG {drawing.Header.InsUnits}. Hãy đổi sang mm.");
            foreach (var layer in drawing.Layers)
            {
                var color = layer.Color;
                doc.LayerColors[layer.Name] = new DxfLayerColor(color.IsTrueColor ? color.GetApproxIndex() : color.Index,
                    color.IsTrueColor ? (color.R << 16) | (color.G << 8) | color.B : null);
            }
            var adapter = new DwgAdapter(doc);
            adapter.ReadEntities(drawing.ModelSpace.Entities, doc.Entities, 0);
            return doc;
        }
        catch (Exception ex) when (ex is not (InvalidDataException or NotSupportedException or OutOfMemoryException or OperationCanceledException))
        {
            // The binary reader can throw several format-specific exception types. Report the affected
            // file through the normal import error path and keep processing the other drawings.
            throw new InvalidDataException($"Không thể đọc DWG {version}: {ex.Message}", ex);
        }
    }

    private sealed class DwgAdapter(Doc doc)
    {
        private const double Degrees = 180 / Math.PI;
        private int _entityCount;
        private int _pairCount;

        public void ReadEntities(IEnumerable<Entity> source, List<RawEntity> target, int depth)
        {
            if (depth > 8) throw new InvalidDataException("Block DWG lồng quá 8 cấp.");
            foreach (var entity in source)
            {
                if (++_entityCount > MaxExpandedEntities) throw new InvalidDataException("DWG có quá nhiều đối tượng.");
                var item = new RawEntity { Type = entity.ObjectName };
                item.Data.Add((8, entity.Layer.Name));
                void Number(int code, double value)
                {
                    if (!double.IsFinite(value)) throw new InvalidDataException("Tọa độ DWG không hợp lệ.");
                    if (++_pairCount > MaxGroupCodePairs) throw new InvalidDataException("DWG vượt giới hạn dữ liệu hình học.");
                    item.Data.Add((code, value.ToString("R", Inv)));
                }
                void XY(int code, XYZ point)
                {
                    Number(code, point.X);
                    Number(code + 10, point.Y);
                }
                void Normal(XYZ normal, bool allowNegative = true)
                {
                    if (!double.IsFinite(normal.X) || !double.IsFinite(normal.Y) ||
                        Math.Abs(normal.X) > 1e-8 || Math.Abs(normal.Y) > 1e-8 ||
                        Math.Abs(Math.Abs(normal.Z) - 1) > 1e-8 || (!allowNegative && normal.Z < 0))
                        throw new InvalidDataException($"DWG có {item.Type} với hướng mặt phẳng chưa được hỗ trợ.");
                    Number(230, normal.Z);
                }

                switch (entity)
                {
                    case Line line:
                        if (Math.Abs(line.StartPoint.Z - line.EndPoint.Z) > 1e-8)
                            throw new InvalidDataException("DWG chứa LINE nghiêng trong không gian 3D.");
                        XY(10, line.StartPoint);
                        XY(11, line.EndPoint);
                        break;
                    case Circle circle:
                        Normal(circle.Normal);
                        XY(10, circle.Center);
                        if (circle.Radius <= 0) throw new InvalidDataException("Bán kính DWG không hợp lệ.");
                        Number(40, circle.Radius);
                        if (circle is Arc arc)
                        {
                            Number(50, arc.StartAngle * Degrees);
                            Number(51, arc.EndAngle * Degrees);
                        }
                        break;
                    case LwPolyline poly:
                        Normal(poly.Normal);
                        if (poly.Vertices.Count < 2) throw new InvalidDataException("DWG chứa polyline thiếu đỉnh.");
                        Number(70, poly.IsClosed ? 1 : 0);
                        foreach (var v in poly.Vertices)
                        {
                            Number(10, v.Location.X);
                            Number(20, v.Location.Y);
                            if (v.Bulge != 0) Number(42, v.Bulge);
                        }
                        break;
                    case Polyline2D poly:
                        Normal(poly.Normal);
                        if (poly.Vertices.Count < 2) throw new InvalidDataException("DWG chứa polyline thiếu đỉnh.");
                        if ((poly.Flags & (PolylineFlags.CurveFit | PolylineFlags.SplineFit)) != 0)
                            throw new InvalidDataException("Hãy chuyển POLYLINE nội suy trong DWG sang polyline 2D thường.");
                        item.Type = "LWPOLYLINE";
                        Number(70, poly.IsClosed ? 1 : 0);
                        foreach (var v in poly.Vertices)
                        {
                            XY(10, v.Location);
                            if (v.Bulge != 0) Number(42, v.Bulge);
                        }
                        break;
                    case Ellipse ellipse:
                        Normal(ellipse.Normal, false);
                        if (ellipse.RadiusRatio <= 0 || Math.Abs(ellipse.MajorAxisEndPoint.Z) > 1e-8)
                            throw new InvalidDataException("Hãy kiểm tra trục ELLIPSE trong mặt phẳng XY của DWG.");
                        XY(10, ellipse.Center);
                        XY(11, ellipse.MajorAxisEndPoint);
                        Number(40, ellipse.RadiusRatio);
                        Number(41, ellipse.StartParameter);
                        Number(42, ellipse.EndParameter);
                        break;
                    case Spline spline:
                        if (spline.ControlPoints.Count < 2)
                            throw new InvalidDataException("DWG có SPLINE thiếu điểm điều khiển. Hãy chuyển thành polyline trong CAD.");
                        if (spline.ControlPoints.Concat(spline.FitPoints).Select(p => p.Z).Distinct().Take(2).Count() > 1)
                            throw new InvalidDataException("DWG chứa SPLINE không đồng phẳng XY.");
                        Number(71, spline.Degree);
                        foreach (var value in spline.Knots) Number(40, value);
                        foreach (var value in spline.Weights) Number(41, value);
                        foreach (var point in spline.ControlPoints) XY(10, point);
                        foreach (var point in spline.FitPoints) XY(11, point);
                        break;
                    case Insert insert:
                        Normal(insert.Normal);
                        var block = insert.Block ?? throw new InvalidDataException("DWG thiếu định nghĩa block.");
                        if (insert.SpatialFilter != null || block.IsUnloaded ||
                            (block.Flags & (BlockTypeFlags.XRef | BlockTypeFlags.XRefOverlay)) != 0)
                            throw new InvalidDataException($"Block '{block.Name}' bị cắt hoặc tham chiếu bên ngoài. Hãy tách block trong CAD.");
                        if (insert.XScale == 0 || insert.YScale == 0) throw new InvalidDataException("Block DWG có tỉ lệ bằng 0.");
                        item.Type = "INSERT";
                        item.Data.Add((2, block.Name));
                        XY(10, insert.InsertPoint);
                        Number(41, insert.XScale);
                        Number(42, insert.YScale);
                        Number(50, insert.Rotation * Degrees);
                        Number(70, insert.ColumnCount);
                        Number(71, insert.RowCount);
                        Number(44, insert.ColumnSpacing);
                        Number(45, insert.RowSpacing);
                        ReadBlock(block, depth);
                        if (insert.HasAttributes) ReadEntities(insert.Attributes, target, depth);
                        break;
                    case AttributeDefinition:
                        continue; // Actual attribute values belong to each INSERT.
                    case TextEntity text:
                        Normal(text.Normal, false);
                        item.Type = "TEXT";
                        XY(10, text.InsertPoint);
                        XY(11, text.AlignmentPoint);
                        Number(40, text.Height);
                        Number(41, text.WidthFactor);
                        Number(50, text.Rotation * Degrees);
                        Number(72, (int)text.HorizontalAlignment);
                        Number(73, (int)text.VerticalAlignment);
                        item.Data.Add((1, text.Value));
                        item.Data.Add((7, text.Style.Name));
                        break;
                    case MText multi:
                        Normal(multi.Normal, false);
                        XY(10, multi.InsertPoint);
                        Number(40, multi.Height);
                        Number(41, multi.RectangleWidth);
                        Number(50, multi.Rotation * Degrees);
                        Number(71, (int)multi.AttachmentPoint);
                        item.Data.Add((1, multi.Value));
                        item.Data.Add((7, multi.Style.Name));
                        break;
                    case Dimension or Hatch or Point or Leader:
                        if (doc.Notices.Count < 20)
                            doc.Notices.Add($"DWG: bỏ qua đối tượng chú thích {item.Type} trên layer {entity.Layer.Name}.");
                        continue;
                    default:
                        throw new InvalidDataException($"DWG có đối tượng {entity.ObjectName} chưa hỗ trợ trên layer '{entity.Layer.Name}'. Hãy chuyển thành đường 2D.");
                }
                target.Add(item);
            }
        }

        private void ReadBlock(BlockRecord block, int depth)
        {
            if (doc.Blocks.ContainsKey(block.Name)) return;
            var origin = block.BlockEntity.BasePoint;
            var def = new BlockDef { Bx = origin.X, By = origin.Y };
            doc.Blocks.Add(block.Name, def);
            ReadEntities(block.Entities, def.Entities, depth + 1);
        }
    }
}
