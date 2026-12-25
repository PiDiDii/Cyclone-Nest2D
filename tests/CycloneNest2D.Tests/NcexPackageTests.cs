using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class NcexPackageTests
{
    private const string Wh = "http://www.weihong.com.cn/cadcam";
    private static readonly NcexStroke Line = new(401, 501, 0, "10", (10, 5), [new((20, 5))], true);

    private static Dictionary<string, string> Cad(bool mark = false)
    {
        static string Svg(int id, bool mark)
        {
            var engraving = mark ? $"""<line wh:id="{id + 2}" wh:layer="1" x1="14" x2="18" y1="9" y2="9"/>""" : "";
            return $"""
                <svg xmlns="http://www.w3.org/2000/svg" xmlns:wh="{Wh}">
                  <g wh:id="{id}" wh:layer="-1">
                    <line wh:id="{id + 1}" wh:layer="0" x1="10" x2="20" y1="5" y2="5"/>
                    {engraving}
                  </g>
                </svg>
                """;
        }
        return new()
        {
            ["CAD/cad.opf"] = """<cad><item href="CAD/CadRoot.xml"/></cad>""",
            ["CAD/CadRoot.xml"] = $"""
                <cadroot xmlns="{Wh}">
                  <Adobes><Adobe idref="2" svgname="adobe2.svg"/><Adobe idref="3" svgname="adobe3.svg"/></Adobes>
                  <Parts><Part idref="10" svgname="part10.svg" params="Name=Thép tấm;"/></Parts>
                  <BaseZone idref="1" count="1" adobeid="2"/>
                  <Results><Result idref="100" count="1" adobeid="3"/></Results>
                </cadroot>
                """,
            ["CAD/Technology.xml"] = $"""<Technology xmlns="{Wh}"/>""",
            ["CAD/adobe2.svg"] = Svg(200, false),
            ["CAD/adobe3.svg"] = Svg(210, false),
            ["CAD/part10.svg"] = Svg(300, mark),
            ["CAD/1_0.svg"] = Svg(400, mark),
            ["CAD/100_0.svg"] = Svg(500, mark)
        };
    }

    private static string Read(ZipArchive file, string name)
    {
        using var source = file.GetEntry(name)!.Open();
        using var reader = new StreamReader(source, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd();
    }

    [Fact]
    public void FirstTwoMembersAndManifestMatchThinkerContainer()
    {
        using var buffer = new MemoryStream();
        NcexPackage.Write(buffer, Cad(), [Line]);
        Assert.True(buffer.CanWrite);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        Assert.Equal(21, archive.Entries.Count);
        Assert.Equal("mimetype", archive.Entries[0].FullName);
        Assert.Equal("META-INF/container.xml", archive.Entries[1].FullName);
        Assert.All(archive.Entries.Take(2), e => Assert.Equal(e.Length, e.CompressedLength));
        Assert.Equal("application/ncex+zip", Read(archive, "mimetype"));
        Assert.Equal(379, archive.Entries[1].Length);
        var container = Read(archive, "META-INF/container.xml");
        Assert.StartsWith("<?xml version=\"1.0\"?>\n<container", container);
        Assert.EndsWith("\n  </rootfiles>\n</container>", container);
        var roots = XElement.Parse(container).Descendants().Attributes("full-path").Select(a => a.Value);
        Assert.Equal(["CAD/cad.opf", "CNC/cnc.opf", "ncex.opf"], roots);
        var root = XElement.Parse(Read(archive, "ncex.opf"));
        XNamespace ns = "http://www.weihong.com.cn/phoenix/ncex";
        Assert.Equal("1.0.0.3", root.Descendants(ns + "identifier").Single().Value);
        Assert.Equal("laser_plane", root.Descendants(ns + "title").Single().Value);
        Assert.Equal(archive.Entries.Skip(2).SkipLast(1).Select(e => e.FullName),
            root.Descendants("item").Attributes("href").Select(a => a.Value));
        Assert.Contains("Thép tấm", Read(archive, "CAD/CadRoot.xml"));
        Assert.Equal("GP = {}\n", Read(archive, "CNC/GlobalParam.zua"));
        Assert.Contains("<validLayers>0</validLayers>", Read(archive, "CNC/Plate0.xml"));
    }

    [Fact]
    public void OrderAndInterruptedCutPreserveBothLeadFlagsAndJointGapInBothZones()
    {
        using var buffer = new MemoryStream();
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
            NcexPackage.Write(buffer, Cad(true),
            [
                new(402, 502, 1, "", (14, 9), [new((18, 9))]),
                new(401, 501, 0, "10", (10, 2.5), [new((10, 5), NcexMoveKind.LeadIn), new((14, 5))]),
                new(401, 501, 0, "10", (14.6, 5), [new((20, 5)), new((20.25, 4), NcexMoveKind.LeadOut)], true)
            ]);
        }
        finally { CultureInfo.CurrentCulture = before; }

        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        foreach (var (zone, id) in new[] { ("Base", 400), ("Plate0", 500) })
        {
            string xml = Read(archive, $"CNC/{zone}.xml");
            Assert.Contains($"href=\"CNC/{zone}-1.zua\" from=\"0\" count=\"4\"", xml);
            Assert.Contains("<validLayers>0,1</validLayers>", xml);
            const string bounds = "10.000000,20.250000,2.500000,9.000000";
            Assert.Contains($"<bound>{bounds}</bound>", xml);
            Assert.Contains($"Laser.WalkFrame;\n{{{bounds}}};", Read(archive, $"CNC/{zone}_Frame.zua"));
            var paths = Read(archive, $"CNC/{zone}-1.zua").Split("Path{\n", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(4, paths.Length);
            Assert.StartsWith("Index=0;\nIsCheckYRoute=true;", paths[0]);
            Assert.StartsWith($"Index=1;\nLayerIndex=1;\nCadId={id + 2};\nPartID=\"\";", paths[1]);
            Assert.StartsWith($"Index=2;\nLayerIndex=0;\nCadId={id + 1};", paths[2]);
            Assert.Contains("StartPosition={X=10, Y=2.5};\nEndPosition={X=14, Y=5};", paths[2]);
            Assert.Contains("{\"LeadInOn\"};\nLaser.LeadIn;\n{\nLaser.LineTo;\n{X=10, Y=5};\n};\nLaser.Flag;\n{\"LeadInOff\"};", paths[2]);
            Assert.DoesNotContain("IsLastPath", paths[2]);
            Assert.DoesNotContain("14.6", paths[2]);
            Assert.StartsWith($"Index=3;\nLayerIndex=0;\nCadId={id + 1};", paths[3]);
            Assert.Contains("IsLastPath=true;\nStartPosition={X=14.6, Y=5};", paths[3]);
            Assert.Contains("{\"LeadOutOn\"};\nLaser.LineTo;\n{X=20.25, Y=4};\nLaser.Flag;\n{\"LeadOutOff\"};", paths[3]);
        }
    }

    [Theory]
    [InlineData(false, "CcwToEx", "10.000000,15.000000,10.000000,15.000000")]
    [InlineData(true, "CwToEx", "5.000000,15.000000,5.000000,15.000000")]
    public void ArcFrameIncludesOnlyExtremaOnItsActualSweep(bool clockwise, string command, string frame)
    {
        using var buffer = new MemoryStream();
        var arc = Line with { Start = (15, 10), PartIds = "10,10", Moves = [new((10, 15), Center: (10, 10), Clockwise: clockwise)] };
        NcexPackage.Write(buffer, Cad(), [arc]);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        var data = Read(archive, "CNC/Plate0-1.zua");
        Assert.Contains("PartID=\"10,10\";", data);
        Assert.Contains($"Laser.{command};\n{{X=10, Y=15, CX=10, CY=10}};", data);
        Assert.Contains($"<bound>{frame}</bound>", Read(archive, "CNC/Plate0.xml"));
    }

    [Fact]
    public void NativeCircleUsesTwoSemicirclesSharingOneCenter()
    {
        using var buffer = new MemoryStream();
        var circle = Line with
        {
            Start = (59, 67),
            Moves = [new((43, 67), Center: (51, 67)), new((59, 67), Center: (51, 67))]
        };
        NcexPackage.Write(buffer, Cad(), [circle]);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        var data = Read(archive, "CNC/Plate0-1.zua");
        Assert.Contains("PathArea={XMin=43, XMax=59, YMin=59, YMax=75};", data);
        Assert.Contains("Laser.CcwToEx;\n{X=43, Y=67, CX=51, CY=67};\nLaser.CcwToEx;\n{X=59, Y=67, CX=51, CY=67};", data);
    }

    [Fact]
    public void InvalidMotionOrLinkRejectsTheWholeArchiveBeforeWriting()
    {
        NcexStroke[] invalid =
        [
            Line with { PartIds = "10\";\n" },
            Line with { PartIds = "10,,11" },
            Line with { PartIds = "10,11" },
            Line with { BaseId = 402 },
            Line with { PlateId = 502 },
            Line with { Layer = 1 },
            Line with { Start = (double.PositiveInfinity, 0) },
            Line with { Moves = [] },
            Line with { Moves = [new((10, 5))] },
            Line with { Moves = [new((double.NaN, 5))] },
            Line with { Moves = [new((20, 5), Center: (20, 6))] },
            Line with { Moves = [new((20, 5), NcexMoveKind.LeadIn)] },
            Line with { Moves = [new((20, 5)), new((21, 6), NcexMoveKind.LeadIn)] }
        ];
        foreach (var stroke in invalid)
        {
            using var buffer = new MemoryStream();
            Assert.Throws<InvalidDataException>(() => NcexPackage.Write(buffer, Cad(), [Line, stroke]));
            Assert.Equal(0, buffer.Length);
        }
    }

    [Fact]
    public void IncompleteCadUnsafePathsAndUnassignedContoursAreRejected()
    {
        var broken = Cad();
        broken.Remove("CAD/part10.svg");
        var folders = Cad();
        folders["CAD/../bad.svg"] = "<svg/>";
        var unlinked = Cad(true);
        var xml = Cad();
        xml["CAD/1_0.svg"] = "<svg>";
        foreach (var cad in new[] { broken, folders, unlinked, xml })
        {
            using var buffer = new MemoryStream();
            Assert.Throws<InvalidDataException>(() => NcexPackage.Write(buffer, cad, [Line]));
            Assert.Equal(0, buffer.Length);
        }
    }
}
