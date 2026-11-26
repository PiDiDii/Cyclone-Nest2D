using System.Globalization;
using System.Text;
using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class ApplicationWorkflowTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "n2d_workflow_" + Guid.NewGuid().ToString("N"));

    public ApplicationWorkflowTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void SelectedLayerShowsMixedModesAndUpdatesOnlyItsMembers()
    {
        var first = new LayerItem("Cut", true, "");
        var second = new LayerItem("CUT", false, "");
        var other = new LayerItem("Mark", false, "");
        var row = new SelectedLayer(1, first.Name, [first, second]);
        Assert.Null(row.Mode);
        row.Mode = LayerMode.Attach;
        Assert.Equal(LayerMode.Attach, row.Mode);
        Assert.Equal(LayerMode.Attach, first.Mode);
        Assert.Equal(LayerMode.Attach, second.Mode);
        Assert.Equal(LayerMode.NotCut, other.Mode);
    }

    [Fact]
    public void LegacySplitRepairPreservesOriginalAndProducesEditableGeometry()
    {
        const string oldHeader = "9\n$ACADVER\n1\nAC1032\n9\n$DWGCODEPAGE\n3\nUTF-8\n9\n$INSUNITS\n70\n4\n9\n$MEASUREMENT\n70\n1\n";
        string path = Path.Combine(_directory, "legacy.dxf");
        File.WriteAllText(path, CreateDxfRectangle(60, 30).Replace("9\n$INSUNITS\n70\n4\n", oldHeader));
        byte[] original = File.ReadAllBytes(path);
        Assert.True(EditablePartDxf.IsLegacySplitFile(path));
        string backup = EditablePartDxf.RepairLegacySplitFile(path);
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.False(EditablePartDxf.IsLegacySplitFile(path));
        Assert.Equal(4, netDxf.DxfDocument.Load(path).Entities.Lines.Count());
        Assert.Equal(60, DxfReader.Read(path).Width);
    }

    [Fact]
    public void CombinedDrawingKeepsHoleLabelsAndIndependentSourcesOnReopen()
    {
        const string end = "0\nENDSEC\n0\nEOF\n";
        string input = CreateDxfRectangle(60, 30).Replace(end, "", StringComparison.Ordinal);
        input += "0\nCIRCLE\n8\nCUT\n10\n12\n20\n12\n40\n3\n";
        input += "0\nLINE\n8\nIV_MARK_THROUGH\n10\n4\n20\n5\n11\n8\n21\n5\n";
        int y = -4;
        foreach (var label in new[] { "VẬT LIỆU: SS400", "PART NUMBER: A-01", "SỐ LƯỢNG: 3", "ĐỘ DÀY: 1,5 mm" })
        {
            input += $"0\nTEXT\n8\nDXF_INFO\n10\n0\n20\n{y}\n40\n2\n1\n{label}\n";
            y -= 3;
        }
        string file = Path.Combine(_directory, "combined.dxf");
        File.WriteAllText(file, input + end);
        var drawing = CombinedDrawing.Read(file);
        var row = Assert.Single(drawing.Labels);
        Assert.True(row.Include, row.Note);
        Assert.Single(drawing.Groups);
        string project = Path.Combine(_directory, "batch.nest2d");
        var vm = new MainViewModel(new FakeDialogs { SaveFile = project });
        Assert.True(vm.SaveProject(false));
        vm.ImportCombinedDrawing(drawing);
        var item = Assert.Single(vm.Parts);
        Assert.Equal(("A-01", 3, 1.5, "SS400"), (item.Name, item.Quantity, item.Thickness, item.Material));
        Assert.NotEqual(file, item.SourcePath);
        var editable = netDxf.DxfDocument.Load(item.SourcePath);
        var hole = Assert.Single(editable.Entities.Circles);
        hole.Radius = 4;
        Assert.True(editable.Save(item.SourcePath));
        Assert.True(item.RescanDxf());
        Assert.Equal(4, Assert.Single(item.Geometry!.Segments.OfType<CircleSeg>()).R);
        Assert.Equal(2, ShapeOps.Build(item.Geometry!).Loops.Count);
        Assert.Single(item.Geometry!.MarkSegments);
        Assert.Empty(item.Geometry.Texts);
        Assert.True(vm.SaveProject(false));
        var restored = new MainViewModel(new FakeDialogs());
        Assert.True(restored.OpenProject(project));
        Assert.Equal(item.SourcePath, Assert.Single(restored.Parts).SourcePath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LayerModesSurviveReopenAndExportOnlyProductionGeometry(bool useBlocks)
    {
        string path = Path.Combine(_directory, "layers_Default_Flat-Pattern1.dxf");
        string project = Path.Combine(_directory, "layers.nest2d");
        string drawing = CreateDxfRectangle(60, 30).Replace("0\nENDSEC\n0\nEOF\n",
            "0\nLINE\n8\nBEND_MARK\n10\n8\n20\n4\n11\n17\n21\n9\n" +
            "0\nTEXT\n8\nNOTE_MARK\n10\n5\n20\n15\n40\n2\n1\nEtch\n" +
            "0\nCIRCLE\n8\nNOTE_SKIP\n10\n20\n20\n20\n40\n2\n0\nENDSEC\n0\nEOF\n", StringComparison.Ordinal);
        File.WriteAllText(path, drawing);

        var vm = new MainViewModel(new FakeDialogs { SaveFile = project });
        Assert.Equal(1, vm.AddPaths(new[] { path }));
        var part = Assert.Single(vm.Parts);
        Assert.Equal("layers", part.DisplayName);
        Assert.Equal("layers_Default_Flat-Pattern1", part.Name);
        Assert.Contains(Path.GetFileName(path), part.FullNameHint);
        Assert.Equal(Enumerable.Range(1, part.Layers.Count), part.Layers.Select(layer => layer.Sequence));
        Assert.Equal(LayerMode.NotCut, part.Layers.Single(layer => layer.Name == "BEND_MARK").Mode);
        part.Layers.Single(layer => layer.Name == "BEND_MARK").Mode = LayerMode.Attach;
        part.Layers.Single(layer => layer.Name == "NOTE_MARK").Mode = LayerMode.Attach;
        part.Flip = true;
        Assert.Equal(60, part.Width);
        Assert.Equal(30, part.Height);
        Assert.Equal(4, part.Geometry!.Segments.Count);
        Assert.True(vm.TryPlaceManually(part, 100, 100));
        vm.RotateSelected();
        Assert.True(vm.SaveProject(false));

        var reopened = new MainViewModel(new FakeDialogs { Folder = _directory });
        Assert.True(reopened.OpenProject(project));
        var restoredPart = Assert.Single(reopened.Parts);
        Assert.Equal(LayerMode.Attach, restoredPart.Layers.Single(layer => layer.Name == "NOTE_MARK").Mode);
        Assert.Equal(LayerMode.NotCut, restoredPart.Layers.Single(layer => layer.Name == "NOTE_SKIP").Mode);
        var sheet = Assert.Single(reopened.Result!.Sheets);
        var placed = Assert.Single(sheet.Placements);
        var transformedMark = Assert.IsType<LineSeg>(Assert.Single(placed.Shape!.MarkSegments));
        Assert.Equal((26d, 52d, 21d, 43d), (transformedMark.X1, transformedMark.Y1, transformedMark.X2, transformedMark.Y2));
        var scene = PreviewBuilder.Build(sheet, reopened.ResultSheet!);
        Assert.True(scene.HasMarks);
        var preview = Assert.Single(scene.Parts);
        Assert.Single(preview.Loops);
        var previewMark = Assert.IsType<LineSeg>(Assert.Single(preview.Marks));
        Assert.Equal((placed.X + 26, placed.Y + 52, placed.X + 21, placed.Y + 43),
            (previewMark.X1, previewMark.Y1, previewMark.X2, previewMark.Y2));

        reopened.ExportDxf(new DxfExportOptions
        {
            PartLayerName = "CNC_CUT",
            MarkLayerName = "CNC_ETCH",
            OutputSheets = true,
            AddPartLabels = true,
            AddNestStatistics = true,
            EnableMicroJoints = false,
            ExportPartsAsBlocks = useBlocks,
            ExportNestsAsBlocks = useBlocks,
            NestOrientation = 90
        });
        string output = Assert.Single(Directory.GetFiles(_directory, "0001-*.dxf"));
        var exported = DxfReader.ReadRaw(output);
        Assert.Equal(4, exported.Shapes.Count(shape => shape.Layer == "CNC_CUT"));
        var mark = Assert.IsType<LineShape>(Assert.Single(exported.Shapes, shape => shape.Layer == "CNC_ETCH"));
        Assert.Equal((placed.Y + 52, sheet.Width - placed.X - 26, placed.Y + 43, sheet.Width - placed.X - 21),
            (mark.X1, mark.Y1, mark.X2, mark.Y2));
        Assert.Equal(5, exported.Shapes.Count);
        Assert.Equal(("Etch", "CNC_ETCH"), (Assert.Single(exported.Texts).Content, exported.Texts[0].Layer));
        Assert.Equal(new[] { "0", "CNC_CUT", "CNC_ETCH" }, exported.LayerColors.Keys.Order().ToArray());
    }

    [Fact]
    public void ImportedDxfWithOnlyExcludedLayersCanBeRepairedByDesignatingCut()
    {
        string path = Path.Combine(_directory, "excluded.dxf");
        File.WriteAllText(path, CreateDxfRectangle(60, 30).Replace("CUT", "BEND_OUTLINE", StringComparison.Ordinal));
        var vm = new MainViewModel(new FakeDialogs());
        Assert.Equal(1, vm.AddPaths(new[] { path }));
        var part = Assert.Single(vm.Parts);
        Assert.True(part.HasDxfError);
        Assert.Single(part.Layers).Mode = LayerMode.Cut;
        Assert.True(part.IsValid);
        Assert.Equal(60, part.Width);
    }

    [Fact]
    public void ManualNestingUndoAndRedoRestoreSheetsPlacementsQuantitiesAndFlags()
    {
        var vm = new MainViewModel(new FakeDialogs());
        var part = PartItem.NewRect("A", 20, 10, 2);
        vm.Parts.Add(part);
        Assert.True(vm.AddManualSheet());
        Assert.True(vm.TryPlaceManually(part, 100, 100));
        var original = Assert.Single(Assert.Single(vm.Result!.Sheets).Placements);
        vm.SetSelectedPlacements(new[] { 0 });
        Assert.True(vm.MoveSelectedAllowInvalid(-200, 0));
        Assert.NotNull(Assert.Single(vm.Scene.Parts).InvalidReason);
        Assert.Equal(original.X - 200, Assert.Single(vm.Scene.Parts).X);
        Assert.True(vm.UndoNestingEdit());
        Assert.Null(Assert.Single(vm.Scene.Parts).InvalidReason);
        Assert.Equal(original.X, Assert.Single(vm.Scene.Parts).X);
        Assert.True(vm.RedoNestingEdit());
        Assert.NotNull(Assert.Single(vm.Scene.Parts).InvalidReason);
        Assert.True(vm.UndoNestingEdit());

        Assert.Equal(1, vm.DeleteSelectedPlacements());
        Assert.False(vm.RedoNestingEdit());
        Assert.Equal(0, part.PlacedQuantity);
        Assert.True(vm.UndoNestingEdit());
        Assert.Equal(1, part.PlacedQuantity);
        Assert.True(Assert.Single(vm.Result!.Sheets).IsModified);
        Assert.True(vm.DeleteSelectedSheet());
        Assert.Null(vm.Result);
        Assert.True(vm.UndoNestingEdit());
        Assert.Equal(original, Assert.Single(Assert.Single(vm.Result!.Sheets).Placements));
        vm.ClearNesting();
        Assert.True(vm.UndoNestingEdit());
        Assert.Equal(1, part.PlacedQuantity);
        Assert.True(vm.RedoNestingEdit());
        Assert.Empty(vm.Sheets);
        Assert.Equal(0, part.PlacedQuantity);
    }

    [Fact]
    public void DeletingASheetRenumbersRemainingPlacementsAndUndoRestoresTheirNumbers()
    {
        var vm = new MainViewModel(new FakeDialogs());
        var part = PartItem.NewRect("A", 20, 10, 2);
        vm.Parts.Add(part);
        Assert.True(vm.TryPlaceManually(part, 100, 100));
        Assert.True(vm.AddManualSheet());
        Assert.True(vm.TryPlaceManually(part, 100, 100));
        vm.SelectedSheet = vm.Sheets[0];
        Assert.True(vm.DeleteSelectedSheet());
        Assert.Equal(1, Assert.Single(Assert.Single(vm.Result!.Sheets).Placements).Instance);
        Assert.True(vm.UndoNestingEdit());
        Assert.Equal(2, vm.Result!.Sheets.Count);
        Assert.Equal(2, Assert.Single(vm.Result.Sheets[1].Placements).Instance);
        Assert.True(vm.RedoNestingEdit());
        Assert.Equal(1, Assert.Single(Assert.Single(vm.Result!.Sheets).Placements).Instance);
    }

    [Fact]
    public async Task FlippedPartUsesMirroredContourInNestingAndKeepsTheSettingOnReopen()
    {
        string path = Path.Combine(_directory, "triangle.dxf");
        File.WriteAllText(path,
            "0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n" +
            "0\nLWPOLYLINE\n8\nCUT\n90\n3\n70\n1\n10\n0\n20\n0\n10\n60\n20\n0\n10\n0\n20\n30\n0\nENDSEC\n0\nEOF\n");
        string project = Path.Combine(_directory, "triangle.nest2d");
        var settings = new NestSettings { AllowRotation = false, MaxSeconds = 3 };
        var stock = new SheetPreset("Stock", 150, 100, "ZAM", 2);
        settings.SheetPresets.Add(stock);
        var vm = new MainViewModel(new FakeDialogs { SaveFile = project }, settings);
        Assert.Equal(1, vm.AddPaths(new[] { path }));
        var part = Assert.Single(vm.Parts);
        part.AssignPreset(stock);
        part.Flip = true;

        await vm.RunSelectedAsync(new[] { part });

        var placed = Assert.Single(Assert.Single(vm.Result!.Sheets).Placements);
        var ends = placed.Shape!.Segments.OfType<LineSeg>()
            .SelectMany(line => new[] { (line.X1, line.Y1), (line.X2, line.Y2) });
        Assert.Contains((60d, 30d), ends);
        Assert.DoesNotContain((0d, 30d), ends);
        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(project));
        Assert.True(Assert.Single(reopened.Parts).Flip);
    }

    [Fact]
    public async Task ImportReportsOpenAndUnreadableDxfAndRescanRepairsTheirRows()
    {
        string open = Path.Combine(_directory, "open.dxf");
        string malformed = Path.Combine(_directory, "T2.5_Q8_broken.dxf");
        File.WriteAllText(open, CreateDxfRectangle(60, 30, closed: false));
        File.WriteAllText(malformed, "malformed DXF\n0");
        var dialogs = new FakeDialogs { SaveFile = Path.Combine(_directory, "review.nest2d") };
        var vm = new MainViewModel(dialogs);

        Assert.Equal(2, vm.AddPaths(new[] { open, malformed }));
        Assert.All(vm.Parts, part => Assert.True(part.HasDxfError));
        Assert.Contains("contour DXF lỗi", vm.Parts[0].Info);
        Assert.Equal(8, vm.Parts[1].Quantity);
        Assert.Equal(2.5, vm.Parts[1].Thickness);
        Assert.Contains("Quét DXF phát hiện 2 chi tiết lỗi", Assert.Single(dialogs.Messages));
        await vm.RunAsync();
        Assert.Null(vm.Result);
        Assert.Contains("contour DXF lỗi", dialogs.Messages[^1]);

        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(dialogs.SaveFile));
        Assert.Equal(2, reopened.Parts.Count);
        Assert.All(reopened.Parts, part => Assert.True(part.HasDxfError));

        foreach (var part in reopened.Parts)
        {
            File.WriteAllText(part.SourcePath, CreateDxfRectangle(60, 30));
            reopened.RescanPartSource(part);
            Assert.True(part.IsValid);
            Assert.False(part.HasDxfError);
            Assert.NotNull(part.Geometry);
        }
        Assert.Equal(8, reopened.Parts[1].Quantity);
    }

    [Fact]
    public void ReopeningProjectBlocksOldExportWhenDxfSourceHasBecomeDamaged()
    {
        string dxf = Path.Combine(_directory, "panel.dxf");
        string path = Path.Combine(_directory, "panel.nest2d");
        File.WriteAllText(dxf, CreateDxfRectangle(60, 30));
        var vm = new MainViewModel(new FakeDialogs { SaveFile = path });
        Assert.Equal(1, vm.AddPaths(new[] { dxf }));
        Assert.True(vm.TryPlaceManually(Assert.Single(vm.Parts), 100, 100));
        Assert.True(vm.SaveProject(false));
        File.WriteAllText(dxf, CreateDxfRectangle(60, 30, closed: false));

        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(path));
        Assert.NotNull(reopened.Result);
        Assert.True(reopened.IsStale);
        Assert.True(Assert.Single(reopened.Parts).HasDxfError);
        Assert.Contains("Hãy chạy nesting lại", Assert.Single(reopened.GetExportValidationErrors()));
    }

    [Fact]
    public void DxfSourceContentChangeBlocksExportBeforeOptionsEvenWhenTimestampIsPreserved()
    {
        string dxf = Path.Combine(_directory, "source.dxf");
        string path = Path.Combine(_directory, "source.nest2d");
        File.WriteAllText(dxf, CreateDxfRectangle(60, 30));
        var vm = new MainViewModel(new FakeDialogs { SaveFile = path });
        Assert.Equal(1, vm.AddPaths(new[] { dxf }));
        Assert.True(vm.TryPlaceManually(Assert.Single(vm.Parts), 100, 100));
        Assert.Null(vm.GetDxfExportBlockReason());
        Assert.True(vm.SaveProject(false));
        var lastWrite = File.GetLastWriteTimeUtc(dxf);
        File.WriteAllText(dxf, CreateDxfRectangle(61, 30));
        File.SetLastWriteTimeUtc(dxf, lastWrite);

        Assert.Contains("quét lại DXF", vm.GetDxfExportBlockReason());
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(path));
        Assert.True(reopened.IsStale);
        Assert.Contains("chạy nesting lại", reopened.GetDxfExportBlockReason());
    }

    [Theory]
    [InlineData("T2.5_Q8_CAP.dxf", 2.5, 8, true)]
    [InlineData("t1,25_q12_CAP_norot.dxf", 1.25, 12, false)]
    [InlineData("T3_Q4_CAP_x9.dxf", 3, 4, true)]
    [InlineData("T2.5_Q0_CAP_x3.dxf", 0, 3, true)]
    [InlineData("T2.5_Q8ABC.dxf", 0, 1, true)]
    public void DxfImportReadsThicknessAndQuantityFromFileName(string name, double thickness, int quantity, bool canRotate)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, CreateDxfRectangle(60, 30));
        var part = PartItem.FromDxf(path);

        Assert.Equal(thickness, part.Thickness);
        Assert.Equal(quantity, part.Quantity);
        Assert.Equal(canRotate, part.CanRotate);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ImportKeepsThicknessWithoutInferringMaterialFromIt(int matchingPresets)
    {
        string path = Path.Combine(_directory, "T2.5_Q8_CAP.dxf");
        File.WriteAllText(path, CreateDxfRectangle(60, 30));
        var settings = new NestSettings();
        settings.SheetPresets.Clear();
        settings.SheetPresets.Add(new SheetPreset("Other", 100, 80, "Other", 3));
        for (int i = 0; i < matchingPresets; i++)
            settings.SheetPresets.Add(new SheetPreset($"Stock {i}", 100, 80, $"Material {i}", 2.5));
        var vm = new MainViewModel(new FakeDialogs(), settings);

        Assert.Equal(1, vm.AddPaths(new[] { path }));
        var part = Assert.Single(vm.Parts);
        Assert.Equal("T2.5_Q8_CAP", part.Name);
        Assert.Equal(2.5, part.Thickness);
        Assert.Equal(8, part.Quantity);
        Assert.Null(part.AssignedPreset);
        Assert.Empty(part.Material);
    }

    [Theory]
    [InlineData("T2.5_Q8__ss400_CAP.dxf", "SS400", "Small")]
    [InlineData("T2.5_Q8_SS400_CAP_norot.dxf", "SS400", "Large")]
    [InlineData("T2.5_Q8_SS4000_CAP.dxf", "", null)]
    [InlineData("T4_Q8_SS400_CAP.dxf", "SS400", null)]
    public void ImportMatchesMaterialThicknessAndSmallestStockThatFits(string name, string material, string? stock)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, CreateDxfRectangle(60, 30));
        var settings = new NestSettings { Margin = 5, AllowRotation = true };
        settings.SheetPresets.Clear();
        settings.SheetPresets.Add(new SheetPreset("ZAM", 100, 100, "ZAM", 2.5));
        settings.SheetPresets.Add(new SheetPreset("Large", 100, 100, "SS400", 2.5));
        settings.SheetPresets.Add(new SheetPreset("Small", 45, 75, "SS400", 2.5));
        settings.SheetPresets.Add(new SheetPreset("Too small", 55, 45, "SS400", 2.5));
        var vm = new MainViewModel(new FakeDialogs(), settings);

        Assert.Equal(1, vm.AddPaths(new[] { path }));
        var part = Assert.Single(vm.Parts);
        Assert.Equal(material, part.Material);
        Assert.Equal(stock, part.AssignedPreset?.Name);
        Assert.Equal(8, part.Quantity);
    }

    [Fact]
    public void ImportingSettingsReplacesCatalogueAndKeepsExistingPartMaterial()
    {
        var oldPreset = new SheetPreset("Original", 100, 80, "SS400", 2.5);
        var vm = new MainViewModel(new FakeDialogs());
        vm.Settings.SheetPresets.Add(oldPreset);
        var part = PartItem.NewRect("Plate", 20, 20);
        part.AssignPreset(oldPreset);
        vm.Parts.Add(part);
        Assert.True(vm.TryPlaceManually(part, 40, 30));
        var imported = new NestSettings { Margin = 8, SearchMode = NestSearchMode.Quality };
        imported.SheetPresets.Clear();
        imported.SheetPresets.Add(new SheetPreset("Receiving stock", 100, 80, "ZAM", 2.5) { Note = "Imported note" });

        vm.ApplyImportedSettings(imported);

        Assert.Equal(imported.ToJson(), vm.Settings.ToJson());
        Assert.Equal("SS400", part.Material);
        Assert.Equal(2.5, part.Thickness);
        Assert.Null(part.AssignedPreset);
        Assert.False(vm.IsStale);
        Assert.Equal(1, part.PlacedQuantity);
        Assert.Empty(vm.GetExportValidationErrors());
    }

    [Fact]
    [Trait("Category", "EndToEnd")]
    public async Task DxfCanBeNestedEditedSavedReopenedAndExported()
    {
        string sourcePath = Path.Combine(_directory, "Part.dxf");
        File.WriteAllText(sourcePath, CreateDxfRectangle(60, 30), new UTF8Encoding(false));

        PartItem part = PartItem.FromDxf(sourcePath);
        var settings = new NestSettings
        {
            SheetWidth = 200,
            SheetHeight = 120,
            Margin = 5,
            Spacing = 3,
            MaxSeconds = 2,
            TargetUtilizationPercent = 0
        };
        var stock = new SheetPreset("SS400 2mm", 200, 120, "SS400", 2);
        settings.SheetPresets.Add(stock);
        part.AssignPreset(stock);

        NestRun run = await NestingService.RunAsync(
            new[] { part.ToDefinition() }, settings, null, CancellationToken.None);
        Assert.Empty(run.Errors);
        SheetResult sheet = Assert.Single(run.Result.Sheets);
        Assert.Single(sheet.Placements);

        var placementService = new ManualPlacementService();
        double originalX = sheet.Placements[0].X;
        Assert.True(placementService.TryMoveSelected(sheet, run.Sheet, new[] { 0 }, 1, 0));
        Assert.Equal(originalX + 1, sheet.Placements[0].X, 6);
        Assert.Empty(Validator.Check(run.Result, run.Sheet));

        string workspacePath = Path.Combine(_directory, "job.nest2d");
        ProjectStore.SaveWorkspace(workspacePath, settings, new[] { part }, run.Result, run.Sheet,
            isStale: false, isEdited: true, run.Elapsed, DateTime.UtcNow);

        var reopenedSettings = new NestSettings();
        var reopened = ProjectStore.LoadWorkspace(workspacePath, reopenedSettings, new List<string>());
        Assert.Single(reopened.Parts);
        Assert.Equal("SS400", reopened.Parts[0].Material);
        Assert.Contains(reopenedSettings.SheetPresets, preset => preset.Material == "SS400" && preset.Thickness == 2);
        Assert.True(reopened.IsEdited);
        Assert.Equal(sheet.Placements[0].X, Assert.Single(Assert.Single(reopened.Result!.Sheets).Placements).X, 6);

        string exportPath = Path.Combine(_directory, "export.dxf");
        var exportedFiles = ExportService.ExportSheets(
            reopened.Result, reopened.ResultSheet!, exportPath,
            new DxfExportOptions { AddPartLabels = true, OutputSheets = true });
        string exportedPath = Assert.Single(exportedFiles);
        DxfPart exported = DxfReader.Read(exportedPath, new DxfReadOptions
        {
            IncludeLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CUT", "PARTS", "SHEET" }
        });
        Assert.True(exported.Width > 0);
        Assert.True(exported.Height > 0);
    }

    private static string CreateDxfRectangle(double width, double height, bool closed = true)
    {
        string F(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
        string Line(double x1, double y1, double x2, double y2) =>
            $"0\nLINE\n8\nCUT\n10\n{F(x1)}\n20\n{F(y1)}\n30\n0\n11\n{F(x2)}\n21\n{F(y2)}\n31\n0\n";
        string entities = Line(0, 0, width, 0) + Line(width, 0, width, height) +
                          Line(width, height, 0, height) + (closed ? Line(0, height, 0, 0) : "");
        return "0\nSECTION\n2\nHEADER\n9\n$INSUNITS\n70\n4\n0\nENDSEC\n" +
               "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n";
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}
