using System.Globalization;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.Tests;

public sealed class DxfExportReportedIssuesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"dxf-export-{Guid.NewGuid():N}");

    public DxfExportReportedIssuesTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void R12WritesAsciiTextAndLayerNames()
    {
        var shape = CreateShape("ĐƯỜNG_CẮT", new DxfLayerColor(7), "Tiếng Việt");
        string path = Path.Combine(_directory, "r12-ascii.dxf");

        DxfExportWriter.Write(new[] { CreateSheet(shape) }, path, new DxfExportOptions
        {
            OutputSheets = false,
            TargetVersion = DxfTargetVersion.R12
        });

        Assert.All(File.ReadAllBytes(path), value => Assert.True(value < 128));
        var raw = DxfReader.ReadRaw(path);
        Assert.Contains(raw.LayerColors.Keys, name => name == "DUONG_CAT");
        Assert.Contains(raw.Texts, text => text.Content == "Tieng Viet");
    }

    [Fact]
    public void R12NestStatisticsUseInvariantNumberFormatting()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            string path = Path.Combine(_directory, "r12-stats.dxf");
            DxfExportWriter.Write(new[] { CreateSheet(CreateShape("CUT", new DxfLayerColor(7)), 1.5) },
                path, new DxfExportOptions
                {
                    AddNestStatistics = true,
                    OutputSheets = false,
                    TargetVersion = DxfTargetVersion.R12
                });

            var stats = Assert.Single(DxfReader.ReadRaw(path).Texts, text => text.Layer == "NEST_STATS");
            Assert.Contains("1.5", stats.Content, StringComparison.Ordinal);
            Assert.Contains("25.0", stats.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("25,0", stats.Content, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void OffLayerVisibilitySurvivesAllExportWriters()
    {
        var color = new DxfLayerColor(-1);
        var shape = CreateShape("OFF", color);
        var sheet = CreateSheet(shape);

        string r12Path = Path.Combine(_directory, "off-r12.dxf");
        DxfExportWriter.Write(new[] { sheet }, r12Path, new DxfExportOptions
        {
            OutputSheets = false,
            TargetVersion = DxfTargetVersion.R12
        });
        Assert.Equal(-1, DxfReader.ReadRaw(r12Path).LayerColors["OFF"].Aci);

        string modernPath = Path.Combine(_directory, "off-modern.dxf");
        DxfExportWriter.Write(new[] { sheet }, modernPath, new DxfExportOptions
        {
            OutputSheets = false,
            TargetVersion = DxfTargetVersion.AutoCAD2007
        });
        Assert.Equal(-1, DxfReader.ReadRaw(modernPath).LayerColors["OFF"].Aci);

        string editablePath = Path.Combine(_directory, "off-editable.dxf");
        EditablePartDxf.Write(shape.Segments, shape.Texts, shape.LayerColors, editablePath);
        Assert.Equal(-1, DxfReader.ReadRaw(editablePath).LayerColors["OFF"].Aci);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private static DxfShape CreateShape(string layer, DxfLayerColor color, string? content = null)
    {
        var texts = content == null
            ? Array.Empty<DxfTextEntity>()
            : new[] { new DxfTextEntity("TEXT", layer, 5, 5, content, 2, 0, 0, 0, "STANDARD") };
        return new DxfShape("Part",
            new Seg[]
            {
                new LineSeg(0, 0, 20, 0, layer),
                new LineSeg(20, 0, 20, 10, layer),
                new LineSeg(20, 10, 0, 10, layer),
                new LineSeg(0, 10, 0, 0, layer)
            },
            1,
            new Dictionary<string, int>(),
            Array.Empty<string>(),
            0,
            new Dictionary<string, DxfLayerColor>(StringComparer.OrdinalIgnoreCase) { [layer] = color },
            texts);
    }

    private static SheetResult CreateSheet(DxfShape shape, double thickness = 1.5)
    {
        var sheet = new SheetResult
        {
            Index = 1,
            Width = 100,
            Height = 100,
            Material = "Steel",
            Thickness = thickness
        };
        sheet.Placements.Add(new Placement("Part", 1, 0, 0, 20, 10, false, shape, Area: 2500));
        return sheet;
    }
}
