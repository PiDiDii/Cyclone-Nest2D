using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CycloneNest2D.Core;

/// <summary>Writes a single-layout, dual CAD/CNC document for offline inspection in Thinker 3.0.</summary>
public static class NcexPackage
{
    private static readonly XNamespace Cad = "http://www.weihong.com.cn/cadcam";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const string Namespace = "http://www.weihong.com.cn/phoenix/ncex";

    // Preserve the 379-byte container used in the Thinker compatibility fixtures.
    // In particular, avoid platform-dependent CRLF and a UTF-8 BOM.
    private const string Container = "<?xml version=\"1.0\"?>\n" +
        "<container version=\"1.0\" xmlns=\"" + Namespace + "\">\n  <rootfiles>\n" +
        "    <rootfile full-path=\"CAD/cad.opf\" media-type=\"application/ncex-package+xml\"/>\n" +
        "    <rootfile full-path=\"CNC/cnc.opf\" media-type=\"application/ncex-package+xml\"/>\n" +
        "    <rootfile full-path=\"ncex.opf\" media-type=\"application/ncex-package+xml\"/>\n" +
        "  </rootfiles>\n</container>";

    public static void Write(Stream output, IReadOnlyDictionary<string, string> cadFiles, IReadOnlyList<NcexStroke> strokes,
        NcexTechnologyProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(cadFiles);
        if (!output.CanWrite || output.CanSeek && (output.Position != 0 || output.Length != 0))
            throw new InvalidDataException("Cần luồng ghi trống để tạo tệp NCEX.");

        var cnc = new NcexCnc(strokes, profile);
        ValidateCad(cadFiles, strokes, profile);
        var files = new Dictionary<string, Action<TextWriter>>(StringComparer.Ordinal);
        cnc.AddFiles(files);
        foreach (var (key, text) in cadFiles) files.Add(key, w => w.Write(text));

        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        Add("mimetype", w => w.Write("application/ncex+zip"), CompressionLevel.NoCompression);
        Add("META-INF/container.xml", w => w.Write(Container), CompressionLevel.NoCompression);
        foreach (var (name, write) in files) Add(name, write);
        Add("ncex.opf", w =>
        {
            w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<package><metadata xmlns=\"" + Namespace + "\" version=\"1.0\">" +
                "<identifier>1.0.0.3</identifier><title>laser_plane</title></metadata><manifest>");
            foreach (var name in files.Keys) w.Write($"<item href=\"{name}\"/>");
            w.Write("</manifest></package>");
        });

        void Add(string name, Action<TextWriter> write, CompressionLevel level = CompressionLevel.Optimal)
        {
            using var entry = archive.CreateEntry(name, level).Open();
            using var writer = new StreamWriter(entry, Utf8);
            write(writer);
        }
    }

    private static void ValidateCad(IReadOnlyDictionary<string, string> files, IReadOnlyList<NcexStroke> strokes,
        NcexTechnologyProfile? profile)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in files.Keys)
        {
            if (!name.StartsWith("CAD/", StringComparison.Ordinal) || name.Length <= 4 ||
                name[4..].Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.')) ||
                name.Contains("..", StringComparison.Ordinal) ||
                !(name.EndsWith(".svg", StringComparison.Ordinal) ||
                  name is "CAD/cad.opf" or "CAD/Technology.xml" or "CAD/CadRoot.xml"))
                throw new InvalidDataException("Tên tệp thành phần CAD không hợp lệ.");
            names.Add(name);
        }

        XElement Read(string name)
        {
            if (!names.Contains(name) || string.IsNullOrWhiteSpace(files[name]))
                throw new InvalidDataException("Thiếu tệp thành phần CAD cần thiết của NCEX.");
            try
            {
                using var input = new StringReader(files[name]);
                using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                return XDocument.Load(reader).Root ?? throw new InvalidDataException("Thiếu dữ liệu XML của NCEX.");
            }
            catch (XmlException ex) { throw new InvalidDataException("XML của NCEX không hợp lệ.", ex); }
        }

        var root = Read("CAD/CadRoot.xml");
        if (root.Name != Cad + "cadroot" ||
            !Read("CAD/cad.opf").Descendants().Any(e => (string?)e.Attribute("href") == "CAD/CadRoot.xml") ||
            Read("CAD/Technology.xml").Name != Cad + "Technology" ||
            root.Elements(Cad + "BaseZone").ToList() is not [var draft] ||
            root.Elements(Cad + "Results").Elements(Cad + "Result").ToList() is not [var plate])
            throw new InvalidDataException("NCEX cần một bản nháp, một mẫu tấm và các liên kết CAD hợp lệ.");
        var parts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entity in root.Descendants().Where(e => e.Name == Cad + "Adobe" || e.Name == Cad + "Part"))
        {
            string name = (string?)entity.Attribute("svgname") ?? "";
            if (!names.Contains("CAD/" + name))
                throw new InvalidDataException("NCEX thiếu hình học của phôi hoặc chi tiết.");
            if (entity.Name == Cad + "Part")
            {
                string id = (string?)entity.Attribute("idref") ?? "";
                if (id.Length == 0 || !id.All(char.IsAsciiDigit) || !parts.Add(id))
                    throw new InvalidDataException("Mã chi tiết CAD bị trùng hoặc sai định dạng.");
            }
        }
        // These are the only non-numeric fields serialized into the path records.
        // A shared group may contain multiple instances of the same part.
        foreach (var stroke in strokes)
            if (stroke.PartIds.Length > 0 && stroke.PartIds.Split(',').Any(id => !parts.Contains(id)))
                throw new InvalidDataException("Mã chi tiết trong đường CNC không khớp với CAD.");
        CheckZone(draft, true);
        CheckZone(plate, false);

        void CheckZone(XElement zone, bool isDraft)
        {
            if (!int.TryParse((string?)zone.Attribute("idref"), out int id) || id < 1 ||
                !int.TryParse((string?)zone.Attribute("count"), out int count) || count < 1 || count > files.Count)
                throw new InvalidDataException("Mã hoặc số lượng hình học của mẫu tấm NCEX không hợp lệ.");
            var ids = new HashSet<int>();
            var layers = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                var svg = Read(FormattableString.Invariant($"CAD/{id}_{i}.svg"));
                foreach (var shape in svg.Descendants().Where(s => s.Attribute(Cad + "id") != null ||
                    s.Name.LocalName is "line" or "circle" or "path" or "rect" or "polyline"))
                {
                    if (!int.TryParse((string?)shape.Attribute(Cad + "id"), out int shapeId) || !ids.Add(shapeId))
                        throw new InvalidDataException("Mã đường CAD trong mẫu tấm bị trùng hoặc sai định dạng.");
                    if (shape.Name.LocalName == "g" || (string?)shape.Attribute(Cad + "machining") == "0") continue;
                    if (!int.TryParse((string?)shape.Attribute(Cad + "layer"), out int layer) || layer is < 0 or > 7)
                        throw new InvalidDataException("Có đường CAD thiếu lớp cắt hoặc khắc.");
                    layers.Add(shapeId, layer);
                }
            }
            var used = new HashSet<int>();
            foreach (var stroke in strokes)
            {
                var cadId = isDraft ? stroke.BaseId : stroke.PlateId;
                if (!layers.TryGetValue(cadId, out int layer) || layer != (profile?.Map(stroke.Layer) ?? stroke.Layer))
                    throw new InvalidDataException("Mã đường hoặc lớp cắt, khắc không khớp giữa CAD và CNC.");
                used.Add(cadId);
            }
            if (used.Count != layers.Count) throw new InvalidDataException("Còn đường CAD chưa có đường chạy CNC.");
        }
    }
}
