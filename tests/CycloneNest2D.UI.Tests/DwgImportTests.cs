using System.Security.Cryptography;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class DwgImportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("nest_dwg_").FullName;
    private string FileName => Path.Combine(_dir, "plate.DWG");
    private static CadDocument Drawing(ACadVersion version = ACadVersion.AC1027)
    {
        var doc = new CadDocument(version);
        doc.Header.InsUnits = UnitsType.Millimeters;
        return doc;
    }

    private static LwPolyline Outline(int width) => new(new LwPolyline.Vertex[]
    {
        new(0, 0), new(width, 0), new(width, 40), new(0, 40)
    }) { IsClosed = true };

    private void Write(CadDocument doc)
    {
        using var stream = File.Create(FileName);
        ACadSharp.IO.DwgWriter.Write(stream, doc);
    }

    [Theory]
    [InlineData(ACadVersion.AC1015)]
    [InlineData(ACadVersion.AC1018)]
    [InlineData(ACadVersion.AC1024)]
    [InlineData(ACadVersion.AC1027)]
    [InlineData(ACadVersion.AC1032)]
    public void ImportPreservesClosedContoursHolesMarkLayersAndOriginalBytes(ACadVersion version)
    {
        var doc = Drawing(version);
        var cut = new Layer("CUT") { Color = new Color(1) };
        var mark = new Layer("MARK") { Color = new Color(0, 255, 0) };
        var plate = Outline(125);
        plate.Layer = cut;
        doc.Entities.Add(plate);
        doc.Entities.Add(new Circle(new XYZ(12, 20, 0), 4) { Layer = cut });
        doc.Entities.Add(new Line(new XYZ(12, 4, 0), new XYZ(20, 4, 0)) { Layer = mark });
        doc.Entities.Add(new TextEntity("P-01") { InsertPoint = new XYZ(40, 20, 0), Height = 3, Layer = mark });
        Write(doc);
        var bytes = File.ReadAllBytes(FileName);
        var part = DxfReader.Read(FileName, new DxfReadOptions { IncludeLayers = ["CUT"], AttachLayers = ["MARK"] });
        Assert.Equal(125, part.Width, 6);
        Assert.Equal(40, part.Height, 6);
        var loops = ShapeOps.Build(part.Geometry);
        Assert.True(loops.Reliable, loops.Problem);
        Assert.Equal(2, loops.Loops.Count);
        Assert.Equal(1, part.Geometry.LayerColors["CUT"].Aci);
        Assert.Single(part.Geometry.MarkSegments);
        Assert.Single(part.Geometry.MarkTexts);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), part.SourceHash);
        Assert.Equal(bytes, File.ReadAllBytes(FileName));
    }

    [Fact]
    public void BulgeAndArcAreCircularAndHaveTheCorrectAngles()
    {
        var doc = Drawing();
        var plate = Outline(120);
        plate.Vertices[1].Bulge = 1;
        doc.Entities.Add(plate);
        doc.Entities.Add(new Arc(new XYZ(12, 20, 0), 5, 0, Math.PI));
        doc.Entities.Add(new Arc(new XYZ(12, 20, 0), 5, Math.PI, 2 * Math.PI));
        Write(doc);
        var part = DxfReader.Read(FileName);
        Assert.Equal(140, part.Width, 6);
        Assert.Equal(40, part.Height, 6);
        var curves = part.Geometry.Segments.OfType<ArcSeg>().ToArray();
        Assert.Equal(3, curves.Length);
        Assert.All(curves, arc => Assert.Equal(Math.PI, Math.Abs(arc.SweepRad), 6));
        Assert.Equal(20, Assert.Single(curves, arc => arc.R > 10).R, 6);
        var loops = ShapeOps.Build(part.Geometry);
        Assert.True(loops.Reliable, loops.Problem);
        Assert.Equal(2, loops.Loops.Count);
    }

    [Fact]
    public void LayerModesAndEtchingSurviveNestingReopenAndDxfExport()
    {
        var doc = Drawing();
        doc.Entities.Add(Outline(60));
        doc.Entities.Add(new Line(new XYZ(8, 4, 0), new XYZ(17, 9, 0)) { Layer = new Layer("BEND_MARK") });
        doc.Entities.Add(new Circle(new XYZ(20, 20, 0), 2) { Layer = new Layer("NOTE_SKIP") });
        Write(doc);
        var project = Path.Combine(_dir, "layers.nest2d");
        var vm = new MainViewModel(new FakeDialogs { SaveFile = project });
        Assert.Equal(1, vm.AddPaths([FileName]));
        var item = Assert.Single(vm.Parts);
        item.Layers.Single(l => l.Name == "BEND_MARK").Mode = LayerMode.Attach;
        item.Flip = true;
        Assert.True(vm.TryPlaceManually(item, 100, 100));
        vm.RotateSelected();
        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs { Folder = _dir });
        Assert.True(reopened.OpenProject(project));
        var part = Assert.Single(reopened.Parts);
        Assert.Equal(LayerMode.Attach, part.Layers.Single(l => l.Name == "BEND_MARK").Mode);
        Assert.Equal(LayerMode.NotCut, part.Layers.Single(l => l.Name == "NOTE_SKIP").Mode);
        var placed = Assert.Single(Assert.Single(reopened.Result!.Sheets).Placements);
        reopened.ExportDxf(new DxfExportOptions { FileLayout = DxfFileLayout.MultipleFiles,
            PartLayerName = "CUT", MarkLayerName = "ETCH", OutputSheets = false });
        var exported = DxfReader.ReadRaw(Assert.Single(Directory.GetFiles(_dir, "0001-*.dxf")));
        Assert.Equal(4, exported.Shapes.Count(shape => shape.Layer == "CUT"));
        var mark = Assert.IsType<LineShape>(Assert.Single(exported.Shapes, shape => shape.Layer == "ETCH"));
        Assert.Equal((placed.X + 36, placed.Y + 52, placed.X + 31, placed.Y + 43),
            (mark.X1, mark.Y1, mark.X2, mark.Y2));
        Assert.Equal(5, exported.Shapes.Count);
    }

    [Fact]
    public void NestedRotatedBlockInInchesInheritsLayerAndScalesOnce()
    {
        var doc = Drawing();
        doc.Header.InsUnits = UnitsType.Inches;
        var inner = new BlockRecord("plate");
        inner.Entities.Add(Outline(100));
        doc.BlockRecords.Add(inner);
        var outer = new BlockRecord("group");
        outer.Entities.Add(new Insert(inner) { Rotation = Math.PI / 2 });
        doc.BlockRecords.Add(outer);
        doc.Entities.Add(new Insert(outer) { InsertPoint = new XYZ(120, 140, 0), Layer = new Layer("CUT") });
        Write(doc);
        var part = DxfReader.Read(FileName);
        Assert.Equal(40 * 25.4, part.Width, 5);
        Assert.Equal(100 * 25.4, part.Height, 5);
        Assert.Contains("CUT", part.OutputLayers);
    }

    [Fact]
    public void CombinedDrawingMatchesInfoLabelsToGeometry()
    {
        var doc = Drawing();
        doc.Entities.Add(new Circle(new XYZ(10, 100, 0), 8));
        var info = new Layer("DXF_INFO") { Color = new Color(3) };
        int y = 80;
        foreach (var text in new[] { "VAT LIEU: SS400", "SO LUONG: 2", "DO DAY: 2", "PART NUMBER: A" })
        {
            doc.Entities.Add(new TextEntity(text) { InsertPoint = new XYZ(2, y, 0), Height = 2, Layer = info });
            y -= 3;
        }
        Write(doc);
        var drawing = CombinedDrawing.Read(FileName);
        var row = Assert.Single(drawing.Labels);
        Assert.Equal("A", row.Name);
        Assert.Equal("2", row.Quantity);
        Assert.Equal(Assert.Single(drawing.Groups).Id, row.GroupId);
        Assert.True(row.Include, row.Note);
    }

    [Fact]
    public async Task MixedFolderProjectReopenAndRescanKeepSourcesAndPriority()
    {
        var doc = Drawing();
        doc.Entities.Add(Outline(100));
        Write(doc);
        File.WriteAllText(Path.Combine(_dir, "round.dxf"),
            "0\nSECTION\n2\nENTITIES\n0\nCIRCLE\n8\nCUT\n10\n0\n20\n0\n40\n5\n0\nENDSEC\n0\nEOF\n");
        File.WriteAllText(Path.Combine(_dir, "readme.txt"), "ignored");
        var index = Path.Combine(_dir, "test.nest2d");
        var vm = new MainViewModel(new FakeDialogs { SaveFile = index });
        Assert.Equal(2, await vm.AddPathsAsync([_dir, FileName]));
        var item = Assert.Single(vm.Parts, p => p.KindText == "DWG");
        Assert.False(item.HasDxfError, item.Error);
        item.Priority = 5;
        Assert.True(vm.SaveProject(true));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(index));
        var loaded = Assert.Single(reopened.Parts, p => p.KindText == "DWG");
        Assert.Equal(FileName, loaded.SourcePath);
        Assert.Equal(100, loaded.Width);
        Assert.Equal(0, (await reopened.RescanProjectDxfAsync()).UpdatedRows);
        var replacement = Drawing();
        replacement.Entities.Add(Outline(101));
        Write(replacement);
        Assert.Equal(1, (await reopened.RescanProjectDxfAsync()).UpdatedRows);
        Assert.Equal(101, loaded.Width);
        Assert.Equal(5, loaded.Priority);
    }

    [Fact]
    public void ChangedDwgContentsBlockExportEvenWithOriginalTimeStamp()
    {
        var doc = Drawing();
        doc.Entities.Add(Outline(60));
        Write(doc);
        var vm = new MainViewModel(new FakeDialogs());
        Assert.Equal(1, vm.AddPaths([FileName]));
        Assert.True(vm.TryPlaceManually(Assert.Single(vm.Parts), 100, 100));
        Assert.Null(vm.GetDxfExportBlockReason());
        var time = File.GetLastWriteTimeUtc(FileName);
        var other = Drawing();
        other.Entities.Add(Outline(65));
        Write(other);
        File.SetLastWriteTimeUtc(FileName, time);
        Assert.Contains("quét lại nguồn", vm.GetDxfExportBlockReason());
    }

    [Fact]
    public async Task BrokenAndNonPlanarDrawingsAreFlaggedWithoutLosingOtherFiles()
    {
        var doc = Drawing();
        doc.Entities.Add(Outline(100));
        doc.Entities.Add(new Line(new XYZ(4, 4, 0), new XYZ(9, 9, 7)));
        Write(doc);
        File.WriteAllText(Path.Combine(_dir, "broken.dwg"), "AC1032");
        File.WriteAllText(Path.Combine(_dir, "unsupported.dwg"), new string('x', 80));
        var vm = new MainViewModel(new FakeDialogs());
        Assert.Equal(3, await vm.AddPathsAsync([_dir]));
        Assert.All(vm.Parts, part =>
        {
            Assert.True(part.HasDxfError);
            Assert.Contains("DWG", part.Info);
        });
    }

    public void Dispose() => Directory.Delete(_dir, true);
}
