using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;
using Xunit.Abstractions;

namespace CycloneNest2D.UI.Tests;

/// <summary>Optional local DXF check. Uses six translated copies in a deliberately poor order.</summary>
public sealed class CamExampleBenchmarkTests(ITestOutputHelper output)
{
    private sealed class LocalDxfFactAttribute : FactAttribute
    {
        public LocalDxfFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CYCLONE_CAM_DXF")))
                Skip = "Set CYCLONE_CAM_DXF to a local DXF for the optional CAM check.";
        }
    }

    [LocalDxfFact]
    public void CompareRouteOnLocalGeometry()
    {
        var part = DxfReader.Read(Environment.GetEnvironmentVariable("CYCLONE_CAM_DXF")!);
        var sheet = new SheetResult { Width = 8 * part.Width + 100, Height = part.Height + 100, Thickness = 2 };
        for (int i = 0; i < 6; i++)
            sheet.Placements.Add(new(part.Name, i + 1, 10 + i * (part.Width + 10), 10,
                part.Width, part.Height, false, part.Geometry));
        if (Environment.GetEnvironmentVariable("CYCLONE_CAM_EXPECT_REJECTED") == "1")
        {
            var error = Assert.Throws<InvalidDataException>(() => CamGeometry.Build(sheet));
            output.WriteLine($"Rejected source geometry: {error.Message}");
            return;
        }
        var paths = CamGeometry.Build(sheet).OrderBy(p => p.Kind)
            .ThenBy(p => p.PartIndex % 2).ThenBy(p => p.PartIndex).ToArray();
        var edits = paths.ToDictionary(p => p.Id, p => new CamPathEdit(p.Id, 0, false));
        var request = new CamOptimizationRequest(0, paths, edits, [], sheet.Width, sheet.Height);
        foreach (var mode in Enum.GetValues<CamOptimizationMode>())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = CamOptimizer.Run(request, mode);
            output.WriteLine($"{mode}: {paths.Length} paths; {result.Before.Travel:F2} → {result.After.Travel:F2} mm; " +
                $"{result.Before.Pierces} → {result.After.Pierces} pierces; {watch.ElapsedMilliseconds} ms");
            Assert.True(result.After.Travel <= result.Before.Travel + 1e-7);
            Assert.True(result.After.Pierces <= result.Before.Pierces);
            Assert.Equal(paths.Length, result.Paths.Count);
            Assert.Equal(result.After, CamOptimizer.Measure(result.Paths, result.Edits, []));
        }
    }

    [LocalDxfFact]
    public void DirectionPresetsKeepAllContoursOnLocalGeometry()
    {
        var part = DxfReader.Read(Environment.GetEnvironmentVariable("CYCLONE_CAM_DXF")!);
        var sheet = new SheetResult { Width = 5 * part.Width + 100, Height = part.Height + 100, Thickness = 2 };
        for (int i = 0; i < 3; i++)
            sheet.Placements.Add(new(part.Name, i + 1, 10 + i * (part.Width + 10), 10,
                part.Width, part.Height, false, part.Geometry));
        var paths = CamGeometry.Build(sheet);
        var request = new CamOptimizationRequest(0, paths,
            paths.ToDictionary(p => p.Id, p => new CamPathEdit(p.Id, 0, false)), [], sheet.Width, sheet.Height);
        foreach (var direction in new[] { CamOrderDirection.Nearest, CamOrderDirection.Rows, CamOrderDirection.RightToLeft })
        {
            var proposal = CamOrderPlanner.Plan(request, new(direction, CamInnerOrder.MatchDirection));
            Assert.Null(proposal.Error);
            var result = Assert.IsType<CamOptimizationResult>(proposal.Result);
            Assert.Equal(paths.Select(p => p.Id).Order(), result.Paths.Select(p => p.Id).Order());
            Assert.True(result.After.Pierces <= result.Before.Pierces);
            output.WriteLine($"{direction}: {result.Paths.Count} paths, {result.After.Travel:F2} mm travel.");
        }
    }
}
