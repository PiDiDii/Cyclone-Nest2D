using System.IO.Compression;
using System.Xml.Linq;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class NcexTechnologyProfileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("CycloneTech-").FullName;
    private const string Wh = "http://www.weihong.com.cn/cadcam";
    private string Reference => Path.Combine(_dir, "reference.ncex");
    public void Dispose() => Directory.Delete(_dir, true);

    // Synthetic values exercise serialization only and are not machining parameters.
    private void Fixture(bool mismatch = false, bool injection = false)
    {
        string Table(int i) => $"{{Index={i},Color={i + 1},Enabled=true,IsUsed=false,Name=[[test]]," +
            $"Punch={{Type=0,PrePunchEnabled=false}},Cut={{Speed=0,Power=0,Frequency=0,Pressure=0}}," +
            $"NoFeelPunch={{Enabled=false}},Counterbore={{Enabled=false}}" +
            (injection && i == 0 ? ",Bad=os.execute([[x]])" : "") + "}";
        int Color(int i) => (((i + 1) & 255) << 16);
        var xml = new XElement(XName.Get("Technology", Wh), Enumerable.Range(0, 8).Select(i =>
            new XElement(XName.Get("Layer", Wh), new XAttribute("color", Color(i)),
                new XAttribute("params", $"[{i}] = {Table(i)},")))).ToString();
        string global = "GP = {" + string.Join(",", Enumerable.Range(0, 8).Select(i =>
            $"[{i}] = {(mismatch && i == 0 ? Table(i).Replace("Type=0", "Type=1") : Table(i))}")) +
            "};\nfunction GP.new(o,d) return d end\n";
        using var zip = ZipFile.Open(Reference, ZipArchiveMode.Create);
        void Add(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        Add("CAD/Technology.xml", xml);
        Add("CNC/GlobalParam.zua", global);
    }

    private static NcexDrawing Drawing()
    {
        var cut = new NcexFigure(401, 0, false, [(10, 5), (20, 5)]);
        var mark = new NcexFigure(402, 1, false, [(14, 9), (18, 9)]);
        return new NcexDrawing("test", 100, 100, 3, 1, .1,
            [new(10, "A", 100, 1, [cut, mark])], [new(20, [10], [cut, mark])],
            [new(401, 402, 0, "10", (10, 5), [new((20, 5))]),
             new(402, 403, 1, "", (14, 9), [new((18, 9))], true)]);
    }

    [Fact]
    public void DefaultReferenceUsesCutZeroAndMarkOne()
    {
        Fixture();
        var profile = NcexDefaultTechnology.Load(Reference);
        Assert.Equal(0, profile.CutLayer);
        Assert.Equal(1, profile.MarkLayer);
        Assert.Equal(Path.Combine(_dir, "Example", "File cong nghe.ncex"),
            NcexDefaultTechnology.ReferencePath(_dir));
    }

    [Fact]
    public void MapsSelectedLayersToBothCadAndCnc()
    {
        Fixture();
        var template = NcexTechnologyTemplate.Load(Reference);
        var profile = template.Map(3, 5);
        Assert.Throws<InvalidDataException>(() => template.Map(3, 3));
        using var stream = new MemoryStream();
        Drawing().Write(stream, profile);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        string Read(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }
        XNamespace wh = Wh;
        var svg = XDocument.Parse(Read("CAD/100_0.svg"));
        Assert.Equal(["3", "5"], svg.Descendants().Where(e => e.Name.LocalName == "line")
            .Select(e => (string?)e.Attribute(wh + "layer")));
        Assert.Contains("LayerIndex=3;", Read("CNC/Plate0-1.zua"));
        Assert.Contains("LayerIndex=5;", Read("CNC/Plate0-1.zua"));
        Assert.Contains("<validLayers>3,5</validLayers>", Read("CNC/Plate0.xml"));
        Assert.Contains("Punch=", Read("CNC/GlobalParam.zua"));
        Assert.DoesNotContain("return d end", Read("CNC/GlobalParam.zua"));
        Assert.Contains("GP[103] = GP.new(GP[3]", Read("CNC/GlobalParam.zua"));
        var layers = XDocument.Parse(Read("CAD/Technology.xml")).Root!.Elements().ToArray();
        Assert.Contains("IsUsed=true", (string)layers[3].Attribute("params")!);
        Assert.Contains("IsUsed=true", (string)layers[5].Attribute("params")!);
        Assert.Contains("IsUsed=false", (string)layers[0].Attribute("params")!);
        File.WriteAllBytes(Path.Combine(_dir, "roundtrip.ncex"), stream.ToArray());
        Assert.Contains(3, NcexTechnologyTemplate.Load(Path.Combine(_dir, "roundtrip.ncex")).UsableLayers);
    }

    [ExternalTemplateFact]
    public void ReadsExternalTemplateWithoutExecutingIt()
    {
        var template = NcexTechnologyTemplate.Load(Environment.GetEnvironmentVariable("CYCLONE_NCEX_TEST_TEMPLATE")!);
        Assert.True(template.UsableLayers.Count >= 2);
        var profile = template.Map(template.UsableLayers[0], template.UsableLayers[1]);
        string output = Path.Combine(_dir, "external-roundtrip.ncex");
        using (var stream = File.Create(output)) Drawing().Write(stream, profile);
        var reloaded = NcexTechnologyTemplate.Load(output);
        Assert.Equal(template.UsableLayers, reloaded.UsableLayers);
    }

    private sealed class ExternalTemplateFactAttribute : FactAttribute
    {
        public ExternalTemplateFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CYCLONE_NCEX_TEST_TEMPLATE")))
                Skip = "Set CYCLONE_NCEX_TEST_TEMPLATE to test a local reference.";
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void RejectsMismatchedTablesAndExpressions(bool mismatch, bool injection)
    {
        Fixture(mismatch, injection);
        Assert.Throws<InvalidDataException>(() => NcexTechnologyTemplate.Load(Reference));
    }
}
