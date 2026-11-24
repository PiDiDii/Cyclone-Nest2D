using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal sealed record AppSettingsProfile(
    NestSettings Nesting, bool DarkTheme, PartGridAlignmentSettings Columns, ReportPreviewPreferences Report)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const int CurrentVersion = 1;

    private sealed class FileData
    {
        [JsonRequired] public int Version { get; init; }
        [JsonRequired] public JsonElement Nesting { get; init; }
        [JsonRequired] public bool DarkTheme { get; init; }
        [JsonRequired] public JsonElement PartColumns { get; init; }
        [JsonRequired] public ReportPreviewPreferences? ReportPreview { get; init; }
    }

    public void Export(string path)
    {
        var data = new FileData
        {
            Version = CurrentVersion,
            Nesting = JsonSerializer.Deserialize<JsonElement>(Nesting.ToJson()),
            DarkTheme = DarkTheme,
            PartColumns = JsonSerializer.Deserialize<JsonElement>(Columns.ToJson()),
            ReportPreview = Report
        };
        // Validate the same snapshot a receiving machine will read.
        Validate(data);
        WriteAtomically(path, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, Json)));
    }

    public static AppSettingsProfile Import(string path) =>
        Validate(JsonSerializer.Deserialize<FileData>(File.ReadAllText(path))
            ?? throw new InvalidDataException("File cấu hình đang trống."));

    private static AppSettingsProfile Validate(FileData data)
    {
        if (data.Version != CurrentVersion)
            throw new InvalidDataException($"Phiên bản cấu hình {data.Version} không được hỗ trợ.");
        if (data.Nesting.ValueKind != JsonValueKind.Object ||
            !data.Nesting.TryGetProperty("SheetPresets", out var presets) || presets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("File cấu hình thiếu danh mục khổ tấm.");

        var nesting = new NestSettings();
        nesting.FromJson(data.Nesting.GetRawText());
        var columns = PartGridAlignmentSettings.FromJson(data.PartColumns.GetRawText());
        var report = data.ReportPreview;
        if (report == null || !Enum.IsDefined(report.Orientation) || !Enum.IsDefined(report.Layout) ||
            !Enum.IsDefined(report.PartLabel) || !Enum.IsDefined(report.PageSelection) ||
            !double.IsFinite(report.ZoomPercent) || report.ZoomPercent is < 10 or > 500 ||
            report.FromPage < 1 || report.ToPage < 1)
            throw new InvalidDataException("Tùy chọn xem báo cáo PDF không hợp lệ.");
        return new AppSettingsProfile(nesting, data.DarkTheme, columns, report);
    }

    public void SaveLocally(string themePath)
    {
        var files = new (string Path, string Contents)[]
        {
            (NestSettings.DefaultFilePath, Nesting.ToJson()),
            (themePath, DarkTheme ? "dark" : "light"),
            (PartGridAlignmentSettings.DefaultFilePath, Columns.ToJson()),
            (ReportPreviewPreferences.FilePath, JsonSerializer.Serialize(Report, Json))
        };
        var previous = files.Select(file =>
            (file.Path, Bytes: File.Exists(file.Path) ? File.ReadAllBytes(file.Path) : null)).ToArray();
        int written = 0;
        try
        {
            foreach (var file in files)
            {
                WriteAtomically(file.Path, Encoding.UTF8.GetBytes(file.Contents));
                written++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var errors = new List<Exception> { ex };
            for (int i = written - 1; i >= 0; i--)
            {
                var (path, bytes) = previous[i];
                try
                {
                    if (bytes == null) File.Delete(path);
                    else WriteAtomically(path, bytes);
                }
                catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException)
                {
                    errors.Add(restoreError);
                }
            }
            if (errors.Count > 1)
                throw new AggregateException("Không thể khôi phục đầy đủ cấu hình cũ.", errors);
            throw;
        }
    }

    private static void WriteAtomically(string path, byte[] contents)
    {
        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, contents);
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
