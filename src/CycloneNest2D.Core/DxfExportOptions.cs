namespace CycloneNest2D.Core;

public enum DxfOutputUnits { Millimeters, Inches }
public enum DxfFileLayout { SingleFile, MultipleFiles }
public enum DxfGeometryStyle { BasicLinesArcs, PolylineApproximation }
public enum DxfTargetVersion { R12, AutoCAD2000, AutoCAD2007, AutoCAD2010, AutoCAD2018 }

/// <summary>Thiết lập xuất DXF độc lập với thiết lập nesting.</summary>
public sealed record DxfExportOptions
{
    public bool ProductionLayers { get; init; }
    public string MarkLayerName { get; init; } = "Mark";
    public bool PartsOnSingleLayer { get; init; }
    public string PartLayerName { get; init; } = "CUT";
    public int NestOrientation { get; init; }
    public bool AddPartLabels { get; init; }
    public bool AddNestStatistics { get; init; }
    public bool OutputSheets { get; init; } = true;
    public string SheetLayerName { get; init; } = "SHEET";
    public DxfFileLayout FileLayout { get; init; } = DxfFileLayout.SingleFile;
    public DxfGeometryStyle GeometryStyle { get; init; } = DxfGeometryStyle.BasicLinesArcs;
    public bool ExportPartsAsBlocks { get; init; }
    public bool ExportNestsAsBlocks { get; init; }
    public bool RemoveCommonEdges { get; init; }
    public DxfOutputUnits Units { get; init; } = DxfOutputUnits.Millimeters;
    public DxfTargetVersion TargetVersion { get; init; } = DxfTargetVersion.R12;

    public static bool AreProductionLayerNamesValid(string cut, string mark)
    {
        static bool Valid(string value) => value.Length is >= 1 and <= 31 && value != "0" &&
            !value.Any(character => char.IsControl(character) || "<>/\\\":;?*|=".Contains(character));
        return Valid(cut) && Valid(mark) && !string.Equals(cut, mark, StringComparison.OrdinalIgnoreCase);
    }
}
