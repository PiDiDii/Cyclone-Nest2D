using System.Text;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class DxfReaderReportedIssuesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"dxf-reader-{Guid.NewGuid():N}");

    public DxfReaderReportedIssuesTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void SplineFitPolylineSkipsFrameControlVertices()
    {
        string vertices =
            Vertex(0, 0, 0) +
            Vertex(100, 0, 0) +
            Vertex(50, 25, 8) +
            Vertex(100, 50, 0) +
            Vertex(0, 50, 0);
        string entities = $"0\nPOLYLINE\n8\nCUT\n70\n5\n{vertices}0\nSEQEND\n";
        var raw = DxfReader.ReadRaw(Save("spline-fit.dxf", Document(entities)));

        var polyline = Assert.IsType<PolyShape>(Assert.Single(raw.Shapes));
        Assert.Equal(4, polyline.Pts.Length);
    }

    [Fact]
    public void ExtraBlankPairLineDoesNotDesynchronizeAndEmptyTextValueIsPreserved()
    {
        const string entities =
            "0\nLINE\n8\nCUT\n\n10\n0\n20\n0\n11\n100\n21\n0\n" +
            "0\nTEXT\n8\nNOTE\n10\n5\n20\n5\n40\n2\n1\n\n" +
            "0\nTEXT\n8\nNOTE\n10\n5\n20\n5\n40\n2\n1\nRetained\n";

        var raw = DxfReader.ReadRaw(Save("blank-pair-line.dxf", Document(entities)));

        var line = Assert.IsType<LineShape>(Assert.Single(raw.Shapes));
        Assert.Equal(100, line.X2);
        Assert.Equal("Retained", Assert.Single(raw.Texts).Content);
    }

    [Fact]
    public void DeclaredUtf8KeepsValidTextWhenOneByteIsMalformed()
    {
        const string beforeText =
            "0\nSECTION\n2\nHEADER\n9\n$DWGCODEPAGE\n3\nUTF-8\n0\nENDSEC\n" +
            "0\nSECTION\n2\nENTITIES\n0\nTEXT\n8\nNOTE\n10\n0\n20\n0\n40\n2\n1\nTiếng Việt";
        const string afterText = "\n0\nENDSEC\n0\nEOF\n";
        byte[] bytes = Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(beforeText))
            .Concat(new byte[] { 0xFF })
            .Concat(Encoding.UTF8.GetBytes(afterText))
            .ToArray();

        var raw = DxfReader.ReadRaw(SaveBytes("invalid-utf8.dxf", bytes));

        Assert.Equal("Tiếng Việt\uFFFD", Assert.Single(raw.Texts).Content);
    }

    [Fact]
    public void DeclaredAnsiCodePageIsUsedForText()
    {
        const string beforeText =
            "0\nSECTION\n2\nHEADER\n9\n$DWGCODEPAGE\n3\nANSI_1252\n0\nENDSEC\n" +
            "0\nSECTION\n2\nENTITIES\n0\nTEXT\n8\nNOTE\n10\n0\n20\n0\n40\n2\n1\nEuro ";
        const string afterText = "\n0\nENDSEC\n0\nEOF\n";
        byte[] bytes = Encoding.ASCII.GetBytes(beforeText)
            .Concat(new byte[] { 0x80 })
            .Concat(Encoding.ASCII.GetBytes(afterText))
            .ToArray();

        var raw = DxfReader.ReadRaw(SaveBytes("ansi-1252.dxf", bytes));

        Assert.Equal("Euro €", Assert.Single(raw.Texts).Content);
    }

    [Fact]
    public void TextOnlyLayerIsNotReportedAsExcludedGeometry()
    {
        string entities = Rectangle("CUT", 100, 50) +
            "0\nTEXT\n8\nNOTE_TEXT\n10\n10\n20\n10\n40\n2\n1\nLabel\n";

        var part = DxfReader.Read(Save("text-only-layer.dxf", Document(entities)));

        Assert.DoesNotContain("NOTE_TEXT", part.ExcludedLayers);
        Assert.Contains("NOTE_TEXT", part.TextOnlyLayers);
        Assert.Contains("NOTE_TEXT", part.Geometry.Layers.Keys);
    }

    [Fact]
    public void NegativeAciIsPreservedForAnOffLayer()
    {
        const string tables =
            "0\nTABLE\n2\nLAYER\n70\n1\n" +
            "0\nLAYER\n2\nOFF\n70\n0\n62\n-1\n6\nCONTINUOUS\n" +
            "0\nENDTAB\n";
        var raw = DxfReader.ReadRaw(Save("off-layer.dxf", Document(Rectangle("OFF", 100, 50), tables)));

        Assert.Equal(-1, raw.LayerColors["OFF"].Aci);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private string Save(string name, string content) =>
        SaveBytes(name, new UTF8Encoding(false).GetBytes(content.Replace("\n", "\r\n")));

    private string SaveBytes(string name, byte[] bytes)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string Document(string entities, string tables = "") =>
        "0\nSECTION\n2\nHEADER\n0\nENDSEC\n" +
        (tables.Length == 0 ? "" : "0\nSECTION\n2\nTABLES\n" + tables + "0\nENDSEC\n") +
        "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n";

    private static string Rectangle(string layer, double width, double height) =>
        $"0\nLINE\n8\n{layer}\n10\n0\n20\n0\n11\n{width}\n21\n0\n" +
        $"0\nLINE\n8\n{layer}\n10\n{width}\n20\n0\n11\n{width}\n21\n{height}\n" +
        $"0\nLINE\n8\n{layer}\n10\n{width}\n20\n{height}\n11\n0\n21\n{height}\n" +
        $"0\nLINE\n8\n{layer}\n10\n0\n20\n{height}\n11\n0\n21\n0\n";

    private static string Vertex(double x, double y, int flags) =>
        $"0\nVERTEX\n8\nCUT\n70\n{flags}\n10\n{x}\n20\n{y}\n";
}
