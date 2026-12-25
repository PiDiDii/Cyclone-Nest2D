using System.Text;
using System.Xml.Linq;
using static CycloneNest2D.Core.NcexFormat;
using PathPoint = (double X, double Y);

namespace CycloneNest2D.Core;

public sealed record NcexGap(int Segment, double Ratio, double Length);
public sealed record NcexLead(bool Arc, double Length, double Radians, double Radius);
public sealed record NcexFigure(int Id, int Layer, bool Fill, IReadOnlyList<PathPoint> Points,
    CircleSeg? Circle = null, bool Clockwise = false, bool Shared = false,
    IReadOnlyList<NcexGap>? Gaps = null, NcexLead? Entry = null, NcexLead? Exit = null);
public sealed record NcexPart(int Id, string Name, double Area, int Count, IReadOnlyList<NcexFigure> Shapes);
public sealed record NcexGroup(int Id, IReadOnlyList<int> PartIds, IReadOnlyList<NcexFigure> Shapes);

/// <summary>One drawing per layout. Draft and result use the same sheet coordinates in millimetres.</summary>
public sealed record NcexDrawing(string Name, double Width, double Height, double Thickness, int Quantity,
    double Utilization, IReadOnlyList<NcexPart> Parts, IReadOnlyList<NcexGroup> Groups,
    IReadOnlyList<NcexStroke> Strokes)
{
    internal static readonly XNamespace Wh = "http://www.weihong.com.cn/cadcam";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n";
    private const string Style = ".layer0 {stroke:rgb(0,0,0);fill:none;stroke-width:0.5;} " +
        ".layer1 {stroke:rgb(125,45,75);fill:none;stroke-width:0.5;}";

    public void Write(Stream output, NcexTechnologyProfile? profile = null)
    {
        if (!(Width > 0 && Height > 0 && Thickness > 0) || Quantity < 1 || Parts.Count == 0)
            throw new InvalidDataException("Thiếu chi tiết hoặc thông số tấm NCEX.");
        var files = new Dictionary<string, string>
        {
            ["CAD/cad.opf"] = Header + "<cad><item href=\"CAD/CadRoot.xml\"/></cad>",
            ["CAD/CadRoot.xml"] = Document(Root()),
            ["CAD/adobe2.svg"] = Sheet(200),
            ["CAD/adobe3.svg"] = Sheet(210)
        };
        foreach (var part in Parts)
        {
            var group = Group(part.Id, $"BindPartID={part.Id};", part.Shapes.Select(s => Shape(s, 0, profile)));
            files.Add($"CAD/part{part.Id}.svg", Image([group], profile));
        }
        files["CAD/1_0.svg"] = Zone(0, profile);
        files["CAD/100_0.svg"] = Zone(1, profile);
        files["CAD/Technology.xml"] = profile?.Template.TechnologyXml(profile.CutLayer, profile.MarkLayer) ?? Document(new XElement(Wh + "Technology",
            Enumerable.Range(0, 8).Select(i => new XElement(Wh + "Layer", new XAttribute("color", i + 1),
                new XAttribute("params", $"[{i}] = {{}},")))));
        NcexPackage.Write(output, files, Strokes, profile);
    }

    private static string Document(XElement root) => Header + root.ToString(SaveOptions.DisableFormatting);
    private static string Image(IEnumerable<XElement> contents, NcexTechnologyProfile? profile = null) => Document(new XElement(Svg + "svg",
        new XAttribute("version", "1.1"), new XAttribute(XNamespace.Xmlns + "wh", Wh.NamespaceName),
        new XElement(Svg + "style", new XAttribute("type", "text/css"), profile == null ? Style :
            string.Join(" ", Enumerable.Range(0, 8).Select(i =>
                $".layer{i} {{stroke:#{profile.Template.Color(i):X6};fill:none;stroke-width:0.5;}}"))), contents));

    // XML escaping alone cannot escape the semicolon-delimited CAD parameter grammar.
    private static string Label(string value)
    {
        string safe = new(value.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' ? c : '_')
            .Take(128).ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "Cyclone" : safe.Trim();
    }

    private XElement Root()
    {
        string t = Number(Thickness);
        XElement Stock(int id, string name, int nested) => new(Wh + "Adobe", new XAttribute("idref", id),
            new XAttribute("svgname", $"adobe{id}.svg"), new XAttribute("params",
                $"Type=4097;Name={name};Thickness={t};Length={Number(Width)};TotalCount={Quantity};NestedCount={nested};"));
        var partInfo = string.Concat(Parts.Select(p => $"({p.Id},{p.Count})"));
        var partNodes = Parts.Select(p =>
        {
            int count = checked(p.Count * Quantity);
            return new XElement(Wh + "Part", new XAttribute("idref", p.Id), new XAttribute("svgname", $"part{p.Id}.svg"),
                new XAttribute("params", $"Type=4096;Name={Label(p.Name)};TotalCount={count};NestedCount={count};" +
                    $"ProcessedCount=0;Thickness={t};Area={Number(p.Area)};RotateStyle=1;Priority=1;PartInPart=1;UseGlobalRotateStrategy=1;"));
        });
        return new XElement(Wh + "cadroot", new XAttribute("version", "1.0"),
            new XElement(Wh + "Adobes", Stock(2, "Draft", 0), Stock(3, "Plate", Quantity)),
            new XElement(Wh + "Parts", partNodes),
            new XElement(Wh + "BaseZone", new XAttribute("idref", 1), new XAttribute("count", 1), new XAttribute("adobeid", 2)),
            new XElement(Wh + "Results",
                new XElement(Wh + "Result", new XAttribute("idref", 100), new XAttribute("count", 1), new XAttribute("adobeid", 3),
                    new XAttribute("params", $"Utilization={Number(Utilization)};Count={Quantity};ResultName={Label(Name)};PartInfo={partInfo};"))));
    }

    private string Sheet(int id)
    {
        var border = Element("path", "polyline", id + 1, 0, false);
        border.Add(new XAttribute("d", $"M0,0 L{Number(Width)},0 L{Number(Width)},{Number(Height)} L0,{Number(Height)} L0,0 "),
            new XAttribute(Wh + "technical", "T={};"));
        var group = Element("g", "group", id, 0, false);
        group.Add(border);
        return Image([group]);
    }

    private string Zone(int offset, NcexTechnologyProfile? profile) => Image(Groups.Select(g =>
    {
        string ids = string.Join(",", g.PartIds);
        var parameters = g.PartIds.Count == 1 ? $"BindPartID={ids};ZonePartID={ids};" : $"GroupType=1;BindPartID={ids};";
        return Group(g.Id + offset, parameters, g.Shapes.Select(s => Shape(s, offset, profile)));
    }), profile);

    private static XElement Group(int id, string parameters, IEnumerable<XElement> shapes)
    {
        var group = Element("g", "group", id, -1, false);
        group.Add(new XAttribute(Wh + "params", parameters), shapes);
        return group;
    }

    private static XElement Element(string tag, string kind, int id, int layer, bool fill) =>
        new(Svg + tag, new XAttribute(Wh + "id", id), new XAttribute(Wh + "class", "cad" + kind),
            new XAttribute(Wh + "layer", layer), new XAttribute(Wh + "isfill", fill ? 1 : 0),
            new XAttribute(Wh + "machining", 1), new XAttribute("class", $"layer{layer}"));

    private static XElement Shape(NcexFigure figure, int offset, NcexTechnologyProfile? profile)
    {
        var p = figure.Points;
        var id = figure.Id + offset;
        int layerIndex = profile?.Map(figure.Layer) ?? figure.Layer;
        XElement item;
        if (figure.Circle is { } circle)
        {
            item = Element("circle", "circle", id, layerIndex, figure.Fill);
            item.Add(new XAttribute("cx", Number(circle.Cx)), new XAttribute("cy", Number(circle.Cy)),
                new XAttribute("r", Number(circle.R)), new XAttribute(Wh + "direction", figure.Clockwise ? 0 : 1));
        }
        else if (p.Count == 2)
        {
            item = Element("line", "line", id, layerIndex, false);
            item.Add(new XAttribute("x1", Number(p[0].X)), new XAttribute("y1", Number(p[0].Y)),
                new XAttribute("x2", Number(p[1].X)), new XAttribute("y2", Number(p[1].Y)));
        }
        else
        {
            item = Element("path", "polyline", id, layerIndex, figure.Fill);
            var data = new StringBuilder();
            for (int i = 0; i < p.Count; i++)
                data.Append(i == 0 ? "M" : " L").Append(Number(p[i].X)).Append(',').Append(Number(p[i].Y));
            if (p[0] == p[^1]) data.Append(" Z");
            item.Add(new XAttribute("d", data.ToString()));
        }
        string layer = profile != null ? "" : figure.Layer == 1 ? "DxfColor=1;DxfLayerName=Mark;DxfLayerId=2;" :
            "DxfColor=7;DxfLayerName=Cut;DxfLayerId=1;";
        item.Add(new XAttribute(Wh + "params", layer + (figure.Shared ? "CoEdge=true;" : "")),
            new XAttribute(Wh + "technical", Technical(figure)));
        return item;
    }

    private static string Technical(NcexFigure figure)
    {
        static string Lead(NcexLead? lead) => lead == null ? "Type=0,Length=0,Angle=0,Radius=0," :
            $"Type={(lead.Arc ? 2 : 1)},Length={Number(lead.Length)},Angle={Number(lead.Radians)},Radius={Number(lead.Radius)},";
        var data = new StringBuilder("T={");
        if (figure.Entry != null || figure.Exit != null)
        {
            data.Append("LeadLine={Pos={Segment=0,Ratio=0,},LeadInBreak=0,Radius = 0,Seal=0,LeadIn={")
                .Append(Lead(figure.Entry)).Append("AbsoluteAngle=0,},LeadOut={").Append(Lead(figure.Exit)).Append("},},");
        }
        if (figure.Gaps is { Count: > 0 } gaps)
        {
            data.Append("MicroConnect={Vision = 1,Length=").Append(Number(gaps[0].Length)).Append(',');
            for (int i = 0; i < gaps.Count; i++)
            {
                var gap = gaps[i];
                data.Append('[').Append(i).Append("]={Segment=").Append(gap.Segment)
                    .Append(",Ratio=").Append(Number(gap.Ratio)).Append(",Length=").Append(Number(gap.Length))
                    .Append(",HasLeadLine=0},");
            }
            data.Append("},");
        }
        return data.Append("};").ToString();
    }
}
