using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;
using Point = (double X, double Y);

namespace CycloneNest2D.UI.Tests;

public sealed class NcexExportTests : IDisposable
{
    private static readonly XNamespace Wh = "http://www.weihong.com.cn/cadcam";
    private readonly string _folder = Directory.CreateTempSubdirectory("CycloneNcex-").FullName;
    private string Project => Path.Combine(_folder, "project.nest2d");
    private string Output => Path.Combine(_folder, "plate.ncex");
    public void Dispose() => Directory.Delete(_folder, true);

    private (MainViewModel Vm, CamEditor Editor) Open(params Placement[][] layouts)
    {
        var result = new NestResult();
        foreach (var layout in layouts)
        {
            var sheet = new SheetResult
            {
                Index = result.Sheets.Count + 1, Width = 300, Height = 200,
                Margin = 2, Spacing = 0, Material = "SS400", Thickness = 3
            };
            sheet.Placements.AddRange(layout);
            result.Sheets.Add(sheet);
        }
        var part = PartItem.NewRect("A", 40, 20, layouts.Sum(x => x.Length));
        part.RestoreMaterialThickness("SS400", 3);
        ProjectStore.SaveWorkspace(Project, new NestSettings(), [part], result, new SheetDefinition(300, 200, 2, 0),
            false, false, TimeSpan.Zero, null);
        var vm = new MainViewModel(new FakeDialogs());
        Assert.True(vm.OpenProject(Project));
        return (vm, Assert.IsType<CamEditor>(vm.OpenCam()));
    }

    [Fact]
    public void ReviewRequiresTechnologyAndAMarkLayerAndDoesNotWriteOrChangeThePlan()
    {
        var shape = new DxfShape("A", ShapeOps.RectShape("A", 40, 20).Segments,
            1, new Dictionary<string, int>(), [], 0, markSegments: [new LineSeg(20, 10, 30, 10)]);
        var (vm, editor) = Open([new Placement("A", 1, 20, 10, 40, 20, false, shape)]);
        var template = NcexTechnologyTemplate.Load(NcexDefaultTechnology.ReferencePath(AppContext.BaseDirectory));
        Assert.Empty(NcexExportService.Check(vm, editor));
        Assert.Contains("công nghệ", Assert.Single(NcexExportService.Review(vm, editor, null)).Text);
        var cutOnly = template.Map(0, null);
        var missingMark = Assert.Single(NcexExportService.Review(vm, editor, cutOnly));
        Assert.Contains("Mark", missingMark.Text);
        Assert.Null(missingMark.Stage);
        Assert.Throws<InvalidDataException>(() => NcexExportService.Export(vm, editor, Output, false, cutOnly));
        Assert.Empty(NcexExportService.Review(vm, editor, template.Map(0, 1)));
        Assert.False(File.Exists(Output));
        Assert.Equal(0, editor.Revision);
        Assert.False(vm.IsProjectDirty);
    }

    [Fact]
    public void ReviewLinksBothSharedEdgeAndKerfProblemsToTheEdgeStage()
    {
        var (vm, editor) = Open([new Placement("A", 1, 20, 20, 40, 20, false),
                                 new Placement("A", 2, 60, 20, 40, 20, false)]);
        var profile = NcexDefaultTechnology.Load(NcexDefaultTechnology.ReferencePath(AppContext.BaseDirectory));
        editor.SetKerf(.3);
        var issues = NcexExportService.Review(vm, editor, profile);
        Assert.Equal(2, issues.Count);
        Assert.All(issues, issue => Assert.Equal(CamTool.Edges, issue.Stage));
        Assert.Equal(NcexExportService.Check(vm, editor), issues.Select(issue => issue.Text));
        editor.SetAllEdges(true, 0);
        Assert.Empty(NcexExportService.Review(vm, editor, profile));
        editor.Undo();
        Assert.Equal(2, NcexExportService.Review(vm, editor, profile).Count);
        Assert.False(File.Exists(Output));
    }

    [Fact]
    public void DestinationRejectsReferenceFilesAndWrongExtensionsBeforeConfirmation()
    {
        string reference = Path.Combine(_folder, "selected.ncex");
        string bundled = Path.Combine(_folder, "bundled.ncex");
        File.WriteAllText(reference, "reference");
        Assert.Throws<InvalidDataException>(() => NcexExportService.ValidateDestination(
            Path.Combine(_folder, "other", "..", "Selected.NCEX"), reference, bundled));
        Assert.Throws<InvalidDataException>(() => NcexExportService.ValidateDestination(bundled, reference, bundled));
        Assert.Throws<InvalidDataException>(() => NcexExportService.ValidateDestination(Output + ".txt", reference));
        Assert.Equal(Output, NcexExportService.ValidateDestination(Output, reference, bundled));
        Assert.Equal("reference", File.ReadAllText(reference));
        Assert.False(File.Exists(Output));
    }

    [Fact]
    public void ExportPreservesPlacedMarkNativeHoleAndEditedOuterInBothZones()
    {
        var shape = new DxfShape("A", [.. ShapeOps.RectShape("A", 40, 20).Segments, new CircleSeg(10, 10, 3)],
            1, new Dictionary<string, int>(), [], 0, markSegments: [new LineSeg(20, 10, 30, 10)]);
        var (vm, editor) = Open([new Placement("A", 1, 20.25, 10, 40, 20, false, shape)]);
        var outer = editor.Selected!;
        editor.Selected = editor.Paths.Single(p => p.Kind == CamPathKind.Mark);
        editor.Reverse();
        editor.Selected = outer;
        editor.SetStart(CamGeometry.Project(outer, 40.25, 10).Fraction);
        editor.JointWidth = .6;
        editor.AddJoint(CamGeometry.Project(outer, 30.25, 30).Fraction);
        editor.AddJoint(CamGeometry.Project(outer, 50.25, 30).Fraction);
        editor.ApplyLeads(CamScope.Path, new CamLead(CamLeadKind.Straight, 3, 90, 0),
            new CamLead(CamLeadKind.Straight, 2, 45, 0));
        Assert.Empty(editor.Error);
        Assert.Equal(2, editor.Joints.Count);
        Assert.Empty(NcexExportService.Check(vm, editor));
        var simulation = editor.Simulation;
        int revision = editor.Revision;
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
            NcexExportService.Export(vm, editor, Output, false);
        }
        finally { CultureInfo.CurrentCulture = previous; }
        Assert.Same(simulation, editor.Simulation);
        Assert.Equal(revision, editor.Revision);
        Assert.True(vm.IsProjectDirty);

        using var zip = ZipFile.OpenRead(Output);
        Assert.Equal("application/ncex+zip", Read(zip, "mimetype"));
        var root = XDocument.Parse(Read(zip, "CAD/CadRoot.xml"));
        var expectedArea = PlacementOutline.For(vm.SelectedNestingPattern!.Sheet.Placements[0]).Area;
        var partParams = (string)root.Descendants(Wh + "Part").Single().Attribute("params")!;
        var resultParams = (string)root.Descendants(Wh + "Result").Single().Attribute("params")!;
        Assert.True(expectedArea < 800);
        Assert.Equal(expectedArea, double.Parse(Regex.Match(partParams, "Area=([^;]+)").Groups[1].Value, CultureInfo.InvariantCulture), 8);
        Assert.Equal(expectedArea / 60000, double.Parse(Regex.Match(resultParams, "Utilization=([^;]+)").Groups[1].Value, CultureInfo.InvariantCulture), 8);
        Assert.Equal("GP={}", Regex.Replace(Read(zip, "CNC/GlobalParam.zua"), @"\s", ""));
        var layers = XDocument.Parse(Read(zip, "CAD/Technology.xml")).Descendants(Wh + "Layer").ToArray();
        Assert.Equal(8, layers.Length);
        Assert.All(layers, layer => Assert.Matches(@"^\[\d+\]\s*=\s*\{\s*\},?$", (string?)layer.Attribute("params")));
        foreach (string name in new[] { "Base", "Plate0" })
        {
            var paths = Zone(zip, name);
            Assert.Equal(5, paths.Count);
            Assert.Equal("1", (string?)paths[0].Cad.Attribute(Wh + "layer"));
            Assert.Equal((50.25, 20d), paths[0].Start);
            Assert.Equal((40.25, 20d), paths[0].End);
            var hole = paths[1];
            Assert.Equal("circle", hole.Cad.Name.LocalName);
            Assert.Equal(30.25, (double)hole.Cad.Attribute("cx")!);
            Assert.Equal(20, (double)hole.Cad.Attribute("cy")!);
            Assert.Equal(3, (double)hole.Cad.Attribute("r")!);
            Assert.Equal(hole.Start, hole.End);
            Assert.Contains("ToEx;", hole.Data);
            Assert.Equal(hole.Segments.Length, Regex.Matches(hole.Data, @"CX=30\.250*,\s*CY=20(?:\.0*)?\}").Count);
            Assert.All(paths.Skip(1), p => Assert.Equal("0", (string?)p.Cad.Attribute(Wh + "layer")));
            var cuts = paths.Skip(2).ToArray();
            var technical = (string)cuts[0].Cad.Attribute(Wh + "technical")!;
            Assert.Contains("LeadLine", technical);
            Assert.Contains("MicroConnect", technical);
            var angles = Regex.Matches(technical, @"\bAngle=([0-9.]+)")
                .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal(2, angles.Length);
            Assert.Equal(Math.PI / 2, angles[0], 7);
            Assert.Equal(Math.PI / 4, angles[1], 7);
            Assert.All(cuts, cut => Assert.Same(cuts[0].Cad, cut.Cad));
            Assert.Contains("LeadInOn", cuts[0].Data);
            Assert.Contains("LeadOutOn", cuts[^1].Data);
            Assert.Equal(.6, Gap(cuts[0], cuts[1]), 7);
            Assert.Equal(.6, Gap(cuts[1], cuts[2]), 7);
            AssertCadGapPositions(cuts, technical);
            AssertLines(simulation.Moves.Where(m => m.PathId == outer.Id), cuts);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShiftedCircleStartKeepsNativeArcs(bool reversed)
    {
        var shape = new DxfShape("A", [.. ShapeOps.RectShape("A", 40, 20).Segments, new CircleSeg(10, 10, 3)],
            1, new Dictionary<string, int>(), [], 0);
        var (vm, editor) = Open([new Placement("A", 1, 20, 20, 40, 20, false, shape)]);
        editor.Selected = editor.Paths.Single(p => p.Kind == CamPathKind.Hole);
        editor.SetStart(.25);
        if (reversed) editor.Reverse();
        NcexExportService.Export(vm, editor, Output, false);
        using var zip = ZipFile.OpenRead(Output);
        var hole = Zone(zip, "Plate0").First();
        Assert.Equal("circle", hole.Cad.Name.LocalName);
        Assert.Equal(2, Regex.Matches(hole.Data, reversed ? @"Laser\.CwToEx;" : @"Laser\.CcwToEx;").Count);
        Assert.Equal(3, double.Hypot(hole.Start.X - 30, hole.Start.Y - 30), 7);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RotatedAndMirroredPlacementsKeepMarkAndHoleInSheetCoordinates(bool mirrored)
    {
        double localX = mirrored ? 30 : 10;
        var shape = new DxfShape("A", [.. ShapeOps.RectShape("A", 40, 20).Segments, new CircleSeg(localX, 8, 3)],
            1, new Dictionary<string, int>(), [], 0,
            markSegments: [new LineSeg(20, 12, mirrored ? 10 : 30, 12)]);
        var (vm, editor) = Open([new Placement("A", 1, 90.5, 35.25, 20, 40, true, shape)]);
        NcexExportService.Export(vm, editor, Output, false);
        using var zip = ZipFile.OpenRead(Output);
        var paths = Zone(zip, "Plate0");
        Assert.Equal((98.5, 55.25), paths[0].Start);
        Assert.Equal((98.5, mirrored ? 45.25 : 65.25), paths[0].End);
        Assert.Equal(102.5, (double)paths[1].Cad.Attribute("cx")!);
        Assert.Equal(35.25 + localX, (double)paths[1].Cad.Attribute("cy")!);
        AssertLines(editor.Simulation.Moves.Where(m => m.PathId == editor.Selected!.Id), paths.Skip(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArcLeadsUseScrapSideCentersAndFollowTheEditedTraversal(bool reversed)
    {
        var (vm, editor) = Open([new Placement("A", 1, 20, 20, 40, 20, false)]);
        editor.SetStart(CamGeometry.Project(editor.Selected!, 40, 20).Fraction);
        if (reversed) editor.Reverse();
        editor.ApplyLeads(CamScope.Path, new CamLead(CamLeadKind.Arc, 0, 90, 2),
            new CamLead(CamLeadKind.Arc, 0, 90, 1));
        Assert.Empty(editor.Error);
        NcexExportService.Export(vm, editor, Output, false);
        using var zip = ZipFile.OpenRead(Output);
        var path = Assert.Single(Zone(zip, "Plate0"));
        Assert.Equal((reversed ? 42d : 38d, 18d), path.Start);
        Assert.Equal((reversed ? 39d : 41d, 19d), path.End);
        Assert.Contains("CX=40, CY=18}", path.Data);
        Assert.Contains("CX=40, CY=19}", path.Data);
        Assert.Equal(2, Regex.Matches(path.Data, reversed ? @"Laser\.CcwToEx;" : @"Laser\.CwToEx;").Count);
        Assert.Contains("LeadInOn", path.Data);
        Assert.Contains("LeadOutOff", path.Data);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void ReorderedSharedEdgeIsCutOnceAndTravelIsNeverWrittenAsCut(double shift)
    {
        var (vm, editor) = Open([new Placement("A", 1, 20, 20, 40, 20, false),
                                 new Placement("A", 2, 60, 20 + shift, 40, 20, false)]);
        Assert.Single(editor.Edges);
        Assert.NotEmpty(NcexExportService.Check(vm, editor));
        Assert.Throws<InvalidDataException>(() => NcexExportService.Export(vm, editor, Output, false));
        Assert.False(File.Exists(Output));
        editor.SetAllEdges(true, 0);
        editor.MoveTo(2);
        Assert.Empty(NcexExportService.Check(vm, editor));
        NcexExportService.Export(vm, editor, Output, false);

        using var zip = ZipFile.OpenRead(Output);
        foreach (string name in new[] { "Base", "Plate0" })
        {
            var paths = Zone(zip, name);
            Assert.Contains(paths, p => ((string?)p.Cad.Attribute(Wh + "params"))?.Contains("CoEdge=true") == true);
            AssertLines(editor.Simulation.Moves, paths);
            var edges = paths.SelectMany(p => p.Segments).ToArray();
            Assert.Equal(240 - (20 - shift), edges.Sum(m => double.Hypot(m.To.X - m.From.X, m.To.Y - m.From.Y)), 7);
            var shared = Assert.Single(edges, m => m.From.X == 60 && m.To.X == 60 &&
                Math.Min(m.From.Y, m.To.Y) == 20 + shift && Math.Max(m.From.Y, m.To.Y) == 40);
            Assert.Equal(20 - shift, Math.Abs(shared.From.Y - shared.To.Y), 7);
        }
    }

    [Fact]
    public void LeadAndJointStayOnTheCorrectSideOfAPartiallySharedEdge()
    {
        var (vm, editor) = Open([new Placement("A", 1, 20, 20, 40, 20, false),
                                 new Placement("A", 2, 60, 28, 40, 20, false)]);
        var left = editor.Selected!;
        editor.SetAllEdges(true, 0);
        editor.SetStart(CamGeometry.Project(left, 40, 20).Fraction);
        editor.ApplyLeads(CamScope.Path, new CamLead(CamLeadKind.Straight, 3, 45, 0),
            new CamLead(CamLeadKind.Straight, 1, 45, 0));
        editor.AddJoint(CamGeometry.Project(left, 40, 40).Fraction);
        editor.MoveTo(2);
        Assert.Empty(editor.Error);
        Assert.Single(editor.EnabledEdges);
        Assert.Single(editor.Joints);
        NcexExportService.Export(vm, editor, Output, false);
        using var zip = ZipFile.OpenRead(Output);
        var paths = Zone(zip, "Plate0");
        AssertLines(editor.Simulation.Moves, paths);
        var leadIn = Assert.Single(paths, p => p.Data.Contains("LeadInOn"));
        var leadOut = Assert.Single(paths, p => p.Data.Contains("LeadOutOff"));
        Assert.NotSame(leadIn.Cad, leadOut.Cad);
        Assert.Contains("MicroConnect", (string?)leadOut.Cad.Attribute(Wh + "technical"));
        Assert.DoesNotContain("MicroConnect", (string?)leadIn.Cad.Attribute(Wh + "technical"));
    }

    [Fact]
    public void OnlyActivePatternIsExportedAndAnOldEditorCannotReplaceAnotherPatternsFile()
    {
        var first = new Placement("A", 1, 20, 20, 40, 20, false);
        var (vm, editor) = Open([first], [first with { Instance = 2 }], [first with { Instance = 3, X = 150 }]);
        Assert.Equal(2, vm.SelectedNestingPattern!.Quantity);
        NcexExportService.Export(vm, editor, Output, false);
        using (var zip = ZipFile.OpenRead(Output))
        {
            var result = Assert.Single(XDocument.Parse(Read(zip, "CAD/CadRoot.xml")).Descendants(Wh + "Result"));
            Assert.Contains("Count=2;", (string?)result.Attribute("params"));
            AssertLines(editor.Simulation.Moves, Zone(zip, "Plate0"));
        }
        var bytes = File.ReadAllBytes(Output);
        vm.SelectedNestingPattern = vm.SheetGroups[0].Patterns[1];
        Assert.NotEmpty(NcexExportService.Check(vm, editor));
        Assert.Throws<InvalidDataException>(() => NcexExportService.Export(vm, editor, Output, true));
        Assert.Equal(bytes, File.ReadAllBytes(Output));
        var next = Assert.IsType<CamEditor>(vm.OpenCam());
        NcexExportService.Export(vm, next, Output, true);
        using var second = ZipFile.OpenRead(Output);
        AssertLines(next.Simulation.Moves, Zone(second, "Plate0"));
    }

    [Fact]
    public void UnsupportedMarkTextCannotBeSilentlyDropped()
    {
        var shape = new DxfShape("A", ShapeOps.RectShape("A", 40, 20).Segments,
            1, new Dictionary<string, int>(), [], 0,
            markTexts: [new DxfTextEntity("TEXT", "Mark", 8, 8, "A-01", 2, 0, 0, 0, "Standard")]);
        var (vm, editor) = Open([new Placement("A", 1, 20, 20, 40, 20, false, shape)]);
        Assert.NotEmpty(NcexExportService.Check(vm, editor));
        Assert.Throws<InvalidDataException>(() => NcexExportService.Export(vm, editor, Output, false));
        Assert.False(File.Exists(Output));
    }

    [Fact]
    public void DestinationAndPreflightFailuresPreserveExistingFiles()
    {
        var (vm, editor) = Open([new Placement("A", 1, 20, 20, 40, 20, false)]);
        File.WriteAllText(Output, "preserve");
        byte[] original = File.ReadAllBytes(Project);
        Assert.ThrowsAny<IOException>(() => NcexExportService.Export(vm, editor, Output, false));
        Assert.Throws<InvalidDataException>(() => NcexExportService.Export(vm, editor, Project, true));
        Assert.Equal(original, File.ReadAllBytes(Project));
        editor.SetKerf(.2);
        Assert.NotEmpty(NcexExportService.Check(vm, editor));
        Assert.Throws<InvalidDataException>(() => NcexExportService.Export(vm, editor, Output, true));
        editor.SetKerf(0);
        Assert.Null(vm.TryMove(0, 32, 25));
        Assert.NotEmpty(NcexExportService.Check(vm, editor));
        Assert.Throws<InvalidDataException>(() => NcexExportService.Export(vm, editor, Output, true));
        Assert.Equal("preserve", File.ReadAllText(Output));
        Assert.Empty(Directory.EnumerateFiles(_folder, "*.tmp"));
    }

    // Read only the emitted text. Never evaluate a ZUA program.
    private static string Read(ZipArchive archive, string name)
    {
        using var reader = new StreamReader(Assert.IsType<ZipArchiveEntry>(archive.GetEntry(name)).Open());
        return reader.ReadToEnd();
    }

    private sealed record Stroke(XElement Cad, string Data, Point Start, Point End, (Point From, Point To)[] Segments);

    private static List<Stroke> Zone(ZipArchive zip, string zoneName)
    {
        var root = XDocument.Parse(Read(zip, "CAD/CadRoot.xml"));
        var zone = Assert.Single(root.Descendants(Wh + (zoneName == "Base" ? "BaseZone" : "Result")));
        var cad = Enumerable.Range(0, (int)zone.Attribute("count")!)
            .SelectMany(i => XDocument.Parse(Read(zip, $"CAD/{zone.Attribute("idref")!.Value}_{i}.svg")).Descendants())
            .Where(e => e.Attribute(Wh + "id") != null)
            .ToDictionary(e => (int)e.Attribute(Wh + "id")!);
        var cnc = XDocument.Parse(Read(zip, $"CNC/{zoneName}.xml"));
        var result = new List<Stroke>();
        foreach (var file in cnc.Descendants("cnc").Elements("item"))
        {
            var script = Read(zip, (string)file.Attribute("href")!);
            foreach (string block in Regex.Split(script, @"\bPath\s*\{").Where(p => p.Contains("CadId=")))
            {
                int Field(string key) => int.Parse(Regex.Match(block, key + @"=(\d+);").Groups[1].Value, CultureInfo.InvariantCulture);
                Assert.Equal(result.Count + 1, Field("Index"));
                var entity = cad[Field("CadId")];
                Assert.Equal((int)entity.Attribute(Wh + "layer")!, Field("LayerIndex"));
                var points = Regex.Matches(block, @"\{X=([-0-9.]+),\s*Y=([-0-9.]+)[,}]").Select(m =>
                    (X: double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                     Y: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).ToArray();
                Assert.True(points.Length >= 3);
                Assert.Equal(points[1], points[^1]);
                var segments = new[] { points[0] }.Concat(points.Skip(2)).Zip(points.Skip(2)).ToArray();
                result.Add(new(entity, block, points[0], points[1], segments));
            }
        }
        Assert.NotEmpty(result);
        return result;
    }

    private static double Gap(Stroke before, Stroke after) =>
        double.Hypot(before.End.X - after.Start.X, before.End.Y - after.Start.Y);

    // Thinker's MicroConnect ratio identifies the first uncut point in the traversal.
    private static void AssertCadGapPositions(Stroke[] cuts, string technical)
    {
        string data = (string)cuts[0].Cad.Attribute("d")!;
        var vertices = Regex.Matches(data, @"[ML]\s*([-0-9.]+),\s*([-0-9.]+)").Select(m =>
            (X: double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
             Y: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).ToArray();
        var gaps = Regex.Matches(technical, @"\[\d+\]=\{Segment=(\d+),Ratio=([0-9.]+),Length=([0-9.]+)");
        Assert.Equal(cuts.Length - 1, gaps.Count);
        foreach (Match gap in gaps)
        {
            int i = int.Parse(gap.Groups[1].Value, CultureInfo.InvariantCulture);
            double t = double.Parse(gap.Groups[2].Value, CultureInfo.InvariantCulture);
            Assert.Equal(.6, double.Parse(gap.Groups[3].Value, CultureInfo.InvariantCulture), 7);
            Assert.InRange(t, 0, 1);
            var a = vertices[i];
            var b = vertices[i + 1];
            var x = a.X + t * (b.X - a.X);
            var y = a.Y + t * (b.Y - a.Y);
            Assert.Single(cuts.Take(cuts.Length - 1), cut => double.Hypot(cut.End.X - x, cut.End.Y - y) < 1e-7);
        }
    }

    private static void AssertLines(IEnumerable<CamMove> expected, IEnumerable<Stroke> exported)
    {
        var on = expected.Where(m => m.Kind is not (CamMotion.Joint or CamMotion.Travel)).ToArray();
        var actual = exported.SelectMany(s => s.Segments).ToArray();
        Assert.Equal(on.Length, actual.Length);
        for (int i = 0; i < on.Length; i++)
        {
            Assert.Equal(on[i].From.X, actual[i].From.X, 7);
            Assert.Equal(on[i].From.Y, actual[i].From.Y, 7);
            Assert.Equal(on[i].To.X, actual[i].To.X, 7);
            Assert.Equal(on[i].To.Y, actual[i].To.Y, 7);
        }
    }
}
