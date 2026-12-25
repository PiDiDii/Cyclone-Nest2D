using System.Globalization;
using static CycloneNest2D.Core.NcexFormat;
using PathPoint = (double X, double Y);

namespace CycloneNest2D.Core;

/// <summary>Serializes one plan twice, with different CAD references for Draft and Plate0.</summary>
internal sealed class NcexCnc
{
    private readonly IReadOnlyList<NcexStroke> _strokes;
    private readonly Bounds[] _areas;
    private readonly Bounds _bounds;
    private readonly string _layers;
    private readonly NcexTechnologyProfile? _profile;

    private readonly record struct Bounds(double MinX, double MaxX, double MinY, double MaxY)
    {
        public Bounds Extend(PathPoint p)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
                throw new InvalidDataException("Tọa độ đường gia công NCEX không hợp lệ.");
            return new(Math.Min(MinX, p.X), Math.Max(MaxX, p.X), Math.Min(MinY, p.Y), Math.Max(MaxY, p.Y));
        }
        public string Area => $"{{XMin={Number(MinX)}, XMax={Number(MaxX)}, YMin={Number(MinY)}, YMax={Number(MaxY)}}}";
        public string Frame => FormattableString.Invariant($"{MinX:F6},{MaxX:F6},{MinY:F6},{MaxY:F6}");
    }

    public NcexCnc(IReadOnlyList<NcexStroke> strokes, NcexTechnologyProfile? profile = null)
    {
        if (strokes is not { Count: > 0 }) throw new InvalidDataException("Không có đường gia công để xuất NCEX.");
        _strokes = strokes;
        _profile = profile;
        _areas = new Bounds[strokes.Count];
        for (int i = 0; i < strokes.Count; i++)
        {
            var stroke = strokes[i];
            if (stroke == null || stroke.BaseId <= 0 || stroke.PlateId <= 0 || stroke.Layer is not (0 or 1) ||
                stroke.Moves is not { Count: > 0 } || stroke.PartIds == null)
                throw new InvalidDataException($"Đường NCEX số {i + 1} có mã, lớp hoặc danh sách chuyển động không hợp lệ.");

            var area = _areas[i] = Measure(stroke);
            _bounds = i == 0 ? area : _bounds.Extend((area.MinX, area.MinY)).Extend((area.MaxX, area.MaxY));
        }
        _layers = string.Join(",", strokes.Select(s => Layer(s.Layer)).Distinct().Order());
    }

    private int Layer(int role) => _profile?.Map(role) ?? role;

    private static Bounds Measure(NcexStroke stroke)
    {
        var p = stroke.Start;
        var box = new Bounds(p.X, p.X, p.Y, p.Y).Extend(p);
        bool contour = false, exiting = false;
        foreach (var move in stroke.Moves)
        {
            if (move == null || !Enum.IsDefined(move.Kind) ||
                move.Kind == NcexMoveKind.LeadIn && contour ||
                move.Kind == NcexMoveKind.LeadOut && !contour ||
                move.Kind == NcexMoveKind.Normal && exiting ||
                stroke.Layer == 1 && move.Kind != NcexMoveKind.Normal)
                throw new InvalidDataException("Thứ tự râu vào, đường cắt và râu ra trong NCEX không hợp lệ.");
            contour |= move.Kind == NcexMoveKind.Normal;
            exiting |= move.Kind == NcexMoveKind.LeadOut;
            var q = move.To;
            box = box.Extend(q);
            if (double.Hypot(q.X - p.X, q.Y - p.Y) <= 1e-10)
                throw new InvalidDataException("Đường NCEX có đoạn bằng 0 hoặc thiếu điểm chia đường tròn.");
            if (move.Center is { } center)
            {
                var radius = double.Hypot(p.X - center.X, p.Y - center.Y);
                var endRadius = double.Hypot(q.X - center.X, q.Y - center.Y);
                if (!double.IsFinite(radius) || radius <= 0 || Math.Abs(radius - endRadius) > 1e-7)
                    throw new InvalidDataException("Cung NCEX có tâm hoặc bán kính không khớp hai đầu mút.");
                var start = Math.Atan2(p.Y - center.Y, p.X - center.X);
                var end = Math.Atan2(q.Y - center.Y, q.X - center.X);
                var sweep = move.Clockwise ? -Geo.Mod2Pi(start - end) : Geo.Mod2Pi(end - start);
                var b = Geo.ArcBounds(new ArcSeg(center.X, center.Y, radius, start, sweep));
                box = box.Extend((b.MinX, b.MinY)).Extend((b.MaxX, b.MaxY));
            }
            p = q;
        }
        if (!contour) throw new InvalidDataException("Đường NCEX chỉ chứa râu cắt.");
        return box;
    }

    public void AddFiles(Dictionary<string, Action<TextWriter>> files)
    {
        const string header = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n";
        files.Add("CNC/cnc.opf", w => w.Write(header +
            "<cnc><item href=\"CNC/Base.xml\"/><item href=\"CNC/Base_Frame.xml\"/>" +
            "<item href=\"CNC/Plate0.xml\"/><item href=\"CNC/Plate0_Frame.xml\"/></cnc>"));
        files.Add("CNC/GlobalParam.zua", w => w.Write(_profile?.Template.GlobalText(_profile.CutLayer, _profile.MarkLayer) ?? "GP = {}\n"));

        string frame = _bounds.Frame;
        string info = $"<additionalInfo><bound>{frame}</bound><validLayers>{_layers}</validLayers></additionalInfo>";
        foreach (string name in new[] { "CNC/Base", "CNC/Plate0" })
        {
            Add(name + "_Frame", "_Frame.zua", 1, "", w =>
                w.Write("Path{\nIndex=0;\nWalkFrame=true;\nLaser.WalkFrame;\n{" + frame + "};\n}"));
            Add(name, "-1.zua", _strokes.Count + 1, info, w => WritePaths(w, name == "CNC/Base"));

            void Add(string xml, string suffix, int count, string metadata, Action<TextWriter> write)
            {
                string file = name + suffix;
                files.Add(file, write);
                files.Add(xml + ".xml", w => w.Write(header +
                    "<root><global><item href=\"CNC/GlobalParam.zua\"/></global>" +
                    $"<cnc><item href=\"{file}\" from=\"0\" count=\"{count.ToString(CultureInfo.InvariantCulture)}\"/></cnc>{metadata}</root>"));
            }
        }
    }

    private static string Point(PathPoint point) => $"{{X={Number(point.X)}, Y={Number(point.Y)}}}";

    private void WritePaths(TextWriter writer, bool draft)
    {
        writer.Write("Path{\nIndex=0;\nIsCheckYRoute=true;\nLaser.PreBeginCheckYRoute;\n");
        writer.Write(_bounds.Area);
        writer.Write(";\n};\n\n");
        for (int i = 0; i < _strokes.Count; i++)
        {
            var stroke = _strokes[i];
            int id = draft ? stroke.BaseId : stroke.PlateId;
            writer.Write(FormattableString.Invariant($"Path{{\nIndex={i + 1};\nLayerIndex={Layer(stroke.Layer)};\nCadId={id};\nPartID=\"{stroke.PartIds}\";\n"));
            if (stroke.Last) writer.Write("IsLastPath=true;\n");
            writer.Write($"StartPosition={Point(stroke.Start)};\nEndPosition={Point(stroke.Moves[^1].To)};\nPathArea={_areas[i].Area};\n");
            WriteMoves(writer, stroke.Moves);
            writer.Write("};\n\n");
        }
    }

    private static void WriteMoves(TextWriter writer, IReadOnlyList<NcexMove> moves)
    {
        for (int i = 0; i < moves.Count; i++)
        {
            var m = moves[i];
            bool begin = i == 0 || moves[i - 1].Kind != m.Kind;
            bool end = i + 1 == moves.Count || moves[i + 1].Kind != m.Kind;
            if (begin && m.Kind == NcexMoveKind.LeadIn)
                writer.Write("Laser.Flag;\n{\"LeadInOn\"};\nLaser.LeadIn;\n{\n");
            if (begin && m.Kind == NcexMoveKind.LeadOut)
                writer.Write("Laser.Flag;\n{\"LeadOutOn\"};\n");

            if (m.Center is { } c)
            {
                writer.Write(m.Clockwise ? "Laser.CwToEx;\n" : "Laser.CcwToEx;\n");
                writer.Write($"{{X={Number(m.To.X)}, Y={Number(m.To.Y)}, CX={Number(c.X)}, CY={Number(c.Y)}}};\n");
            }
            else
            {
                if (begin || moves[i - 1].Center != null) writer.Write("Laser.LineTo;\n");
                writer.Write(Point(m.To));
                writer.Write(";\n");
            }

            if (end && m.Kind == NcexMoveKind.LeadIn) writer.Write("};\nLaser.Flag;\n{\"LeadInOff\"};\n");
            if (end && m.Kind == NcexMoveKind.LeadOut) writer.Write("Laser.Flag;\n{\"LeadOutOff\"};\n");
        }
    }
}
