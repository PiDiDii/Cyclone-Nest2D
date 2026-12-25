using System.IO;
using System.Text.Json;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal enum ReportZoomMode { Page, Width, Custom }

internal sealed class ReportPreviewPreferences
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public NestingPageOrientation Orientation { get; set; } = NestingPageOrientation.Landscape;
    public NestingPageLayout Layout { get; set; } = NestingPageLayout.OnePerPage;
    public PartLabelMode PartLabel { get; set; } = PartLabelMode.PartName;
    public ReportZoomMode ZoomMode { get; set; } = ReportZoomMode.Page;
    public double ZoomPercent { get; set; } = 100;
    public ReportPageSelection PageSelection { get; set; } = ReportPageSelection.AllPages;
    public int FromPage { get; set; } = 1;
    public int ToPage { get; set; } = 1;

    internal static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nesting2D", "report-preview.json");

    public static ReportPreviewPreferences Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new ReportPreviewPreferences();
            var loaded = JsonSerializer.Deserialize<ReportPreviewPreferences>(File.ReadAllText(FilePath));
            if (loaded is null) return new ReportPreviewPreferences();
            if (!Enum.IsDefined(loaded.Orientation)) loaded.Orientation = NestingPageOrientation.Landscape;
            if (!Enum.IsDefined(loaded.Layout)) loaded.Layout = NestingPageLayout.OnePerPage;
            // The old combined ID + name setting was persisted as 3. Keep the other numeric values intact.
            if (!Enum.IsDefined(loaded.PartLabel)) loaded.PartLabel = PartLabelMode.IdNumber;
            if (!Enum.IsDefined(loaded.ZoomMode)) loaded.ZoomMode = ReportZoomMode.Page;
            if (!Enum.IsDefined(loaded.PageSelection)) loaded.PageSelection = ReportPageSelection.AllPages;
            loaded.ZoomPercent = Math.Clamp(double.IsFinite(loaded.ZoomPercent) ? loaded.ZoomPercent : 100, 10, 500);
            loaded.FromPage = Math.Max(1, loaded.FromPage);
            loaded.ToPage = Math.Max(1, loaded.ToPage);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new ReportPreviewPreferences();
        }
    }

    public string? Save()
    {
        try
        {
            ProjectStore.WriteAtomically(FilePath, temporary =>
                File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions)));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }
}
