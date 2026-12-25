using CycloneNest2D.Core;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal enum NestingPageOrientation
{
    Landscape,
    Portrait
}

internal enum NestingPageLayout
{
    OnePerPage,
    TwoPerPage
}

internal enum ReportPageSelection
{
    AllPages,
    OddPages,
    PageRange
}

internal sealed record NestingReportPart(
    int Id, string Name, double Width, double Height, double Thickness, double AreaPerPart, int QuantityOnSheet);

internal sealed record NestingReportMaterialGroup(string Material, double Thickness)
{
    public string Label => $"{Material} · {Thickness:0.###} mm";
}

internal sealed record NestingSheetSummary
{
    public required SheetResult Sheet { get; init; }
    public required SheetDefinition Definition { get; init; }
    public required string PlateName { get; init; }
    public required int PlateQuantity { get; init; }
    public int ModifiedSheetCount { get; init; }
    public required int NestNumber { get; init; }
    public required int NestCount { get; init; }
    public required double SheetArea { get; init; }
    public required double UsedPartArea { get; init; }
    public required double NestEfficiency { get; init; }
    public required double SheetUtilization { get; init; }
    public required double WasteRate { get; init; }
    public required IReadOnlyList<NestingReportPart> Parts { get; init; }
}

internal sealed class NestingReportDocument
{
    public required string ProjectName { get; init; }
    public required IReadOnlyList<NestingSheetSummary> SheetSummaries { get; init; }
    public required IReadOnlyDictionary<string, int> PartIds { get; init; }
    public DateTime? CompletedAt { get; init; }

    public IReadOnlyList<NestingReportMaterialGroup> MaterialGroups => SheetSummaries
        .GroupBy(summary => (Material: MaterialKey(summary.Sheet.Material), Thickness: Math.Round(summary.Sheet.Thickness, 4)))
        .OrderBy(group => group.First().Sheet.Material, StringComparer.OrdinalIgnoreCase)
        .ThenBy(group => group.Key.Thickness)
        .Select(group => new NestingReportMaterialGroup(group.First().Sheet.Material, group.Key.Thickness))
        .ToList();

    public NestingReportDocument ForGroup(NestingReportMaterialGroup group)
    {
        var matches = SheetSummaries.Where(summary =>
            MaterialKey(summary.Sheet.Material) == MaterialKey(group.Material) &&
            Math.Round(summary.Sheet.Thickness, 4) == Math.Round(group.Thickness, 4)).ToList();
        return new NestingReportDocument
        {
            ProjectName = ProjectName,
            PartIds = PartIds,
            CompletedAt = CompletedAt,
            SheetSummaries = matches.Select((summary, index) => summary with
            {
                NestNumber = index + 1,
                NestCount = matches.Count
            }).ToList()
        };
    }

    private static string MaterialKey(string? material) => (material ?? "").Trim().ToUpperInvariant();
}

internal static class NestingReportBuilder
{
    public static NestingReportDocument Build(MainViewModel vm)
    {
        var result = vm.Result ?? throw new InvalidOperationException("Chưa có kết quả nesting.");
        if (result.Sheets.Count == 0) throw new InvalidOperationException("Kết quả nesting không có tấm.");

        var allPlacements = result.Sheets.SelectMany(sheet => sheet.Placements).ToList();
        var names = allPlacements.Select(placement => placement.PartName)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var ids = names.Select((name, index) => (name, id: index + 1))
            .ToDictionary(item => item.name, item => item.id, StringComparer.OrdinalIgnoreCase);
        var sourceParts = vm.Parts.GroupBy(part => part.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var patterns = vm.SheetGroups.SelectMany(group => group.Patterns)
            .OrderBy(pattern => pattern.Number)
            .ToList();
        var summaries = new List<NestingSheetSummary>(patterns.Count);
        for (int patternIndex = 0; patternIndex < patterns.Count; patternIndex++)
        {
            var pattern = patterns[patternIndex];
            var sheet = pattern.Sheet;
            double sheetArea = sheet.Width * sheet.Height;
            bool lengthAlongX = sheet.Width >= sheet.Height;
            double maxLengthEdge = sheet.Placements.Count == 0 ? 0 : sheet.Placements.Max(placement =>
                lengthAlongX ? placement.X + placement.Width : placement.Y + placement.Height);
            var definition = vm.DefinitionFor(sheet);
            double margin = definition.Margin;
            double usedLength = Math.Max(0, maxLengthEdge - margin);
            double usableShortSide = Math.Max(0, Math.Min(sheet.Width, sheet.Height) - 2 * margin);
            double envelopeArea = usableShortSide * usedLength;
            double utilization = sheetArea > 0 ? Math.Clamp(sheet.UsedArea / sheetArea, 0, 1) : 0;
            double efficiency = envelopeArea > 0 ? Math.Clamp(sheet.UsedArea / envelopeArea, 0, 1) : 0;
            var sheetParts = sheet.Placements
                .GroupBy(placement => placement.PartName, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => ids.GetValueOrDefault(group.Key, int.MaxValue))
                .Select(group =>
                {
                    sourceParts.TryGetValue(group.Key, out var source);
                    int count = group.Count();
                    return new NestingReportPart(
                        ids.GetValueOrDefault(group.Key), group.Key,
                        source?.Width ?? group.First().Width,
                        source?.Height ?? group.First().Height,
                        source?.Thickness ?? 0,
                        group.Sum(placement => placement.NetArea) / Math.Max(1, count),
                        count);
                }).ToList();

            summaries.Add(new NestingSheetSummary
            {
                Sheet = sheet,
                Definition = definition,
                PlateName = pattern.Name,
                PlateQuantity = pattern.Quantity,
                ModifiedSheetCount = pattern.ModifiedSheetCount,
                NestNumber = patternIndex + 1,
                NestCount = patterns.Count,
                SheetArea = sheetArea,
                UsedPartArea = sheet.UsedArea,
                NestEfficiency = efficiency,
                SheetUtilization = utilization,
                WasteRate = 1 - utilization,
                Parts = sheetParts
            });
        }

        return new NestingReportDocument
        {
            ProjectName = vm.ProjectName,
            SheetSummaries = summaries,
            PartIds = ids,
            CompletedAt = vm.LastNestAt
        };
    }
}

internal static class NestingReportPagePlan
{
    public static IReadOnlyList<ReportPage> SelectPages(IReadOnlyList<ReportPage> pages,
        ReportPageSelection selection, int fromPage, int toPage) =>
        selection switch
        {
            ReportPageSelection.AllPages => pages,
            ReportPageSelection.OddPages => pages.Where(page => page.Number % 2 == 1).ToArray(),
            ReportPageSelection.PageRange => ReportPagination.SelectRange(pages, fromPage, toPage),
            _ => []
        };

    public const double DipPerPoint = 96d / 72;

    public static double PageWidthDip(NestingPageOrientation orientation) =>
        ReportPagination.PageWidth(orientation == NestingPageOrientation.Landscape) * DipPerPoint;

    public static double PageHeightDip(NestingPageOrientation orientation) =>
        ReportPagination.PageHeight(orientation == NestingPageOrientation.Landscape) * DipPerPoint;

    public static IReadOnlyList<ReportPage> Build(
        NestingReportDocument report, NestingPageOrientation orientation, NestingPageLayout layout) =>
        ReportPagination.Build(report.SheetSummaries.Select(sheet => new ReportSheetInfo(sheet.Parts.Count, sheet.Definition)).ToArray(),
            orientation == NestingPageOrientation.Landscape, layout == NestingPageLayout.TwoPerPage);
}
