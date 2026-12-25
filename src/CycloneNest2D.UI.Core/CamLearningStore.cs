using System.Text.Json;

namespace CycloneNest2D.UI;

/// <summary>Local operator observations. A failed read never replaces the existing history.</summary>
public static class CamLearningStore
{
    private const int MaxRows = 10000;
    private sealed record History(int Version, CamObservation[] Rows);

    public static IReadOnlyList<CamObservation> Read(string path)
    {
        if (!File.Exists(path)) return [];
        var info = new FileInfo(path);
        if (info.Length > 16 * 1024 * 1024) throw new InvalidDataException("Tệp dữ liệu quá lớn.");
        using var stream = File.OpenRead(path);
        History? history;
        try { history = JsonSerializer.Deserialize<History>(stream); }
        catch (JsonException ex) { throw new InvalidDataException("Tệp dữ liệu gia công bị lỗi.", ex); }
        if (history is not { Version: 1, Rows: not null } || history.Rows.Length > MaxRows ||
            history.Rows.Any(row => row == null || !row.IsValid))
            throw new InvalidDataException("Phiên bản hoặc nội dung dữ liệu gia công không hợp lệ.");
        return history.Rows;
    }

    public static void Append(string path, CamObservation observation)
    {
        if (!observation.IsValid) throw new InvalidDataException("Dữ liệu thời gian không hợp lệ.");
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        using var gate = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var rows = Read(path);
        if (rows.Count >= MaxRows) throw new InvalidDataException("Đã đạt giới hạn 10.000 lần chạy.");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(output, new History(1, rows.Append(observation).ToArray()));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
