namespace CycloneNest2D.UI;

public sealed record GroupMetrics(long Requested, long Placed, int Patterns, double UsedArea, double StockArea,
    double TotalSeconds, double LastSeconds, DateTime? LastAt)
{
    public static GroupMetrics From(IEnumerable<PartItem> parts, CycloneNest2D.Core.NestResult? result, int patterns,
        double totalSeconds, TimeSpan lastDuration, DateTime? lastAt)
    {
        var sheets = result?.Sheets;
        return new(parts.Sum(p => (long)p.Quantity), sheets?.Sum(s => (long)s.Placements.Count) ?? 0, patterns,
            sheets?.Sum(s => s.UsedArea) ?? 0, sheets?.Sum(s => s.Width * s.Height) ?? 0,
            totalSeconds, lastDuration.TotalSeconds, lastAt);
    }
}

/// <summary>One independently saved material/thickness workspace referenced by a project.</summary>
public sealed class ProjectGroupItem : ObservableObject
{
    private string _name;
    private string _path;
    private int _partCount;
    private int _sheetCount;

    public ProjectGroupItem(string id, string name, string path)
    {
        Id = id;
        _name = name;
        _path = path;
    }

    private GroupMetrics? _metrics;
    public GroupMetrics? Metrics
    {
        get => _metrics;
        set { if (Set(ref _metrics, value)) OnPropertyChanged(nameof(RemainingLabel)); }
    }
    public string RemainingLabel => Metrics is { } m ? $"Còn {Math.Max(0, m.Requested - m.Placed)} chi tiết" : "Chưa có thống kê";
    public string Id { get; }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Path { get => _path; set => Set(ref _path, value); }
    public int PartCount { get => _partCount; set { if (Set(ref _partCount, value)) OnPropertyChanged(nameof(Summary)); } }
    public int SheetCount { get => _sheetCount; set { if (Set(ref _sheetCount, value)) OnPropertyChanged(nameof(Summary)); } }
    public string Summary => $"{PartCount} chi tiết · {SheetCount} tấm";
    public override string ToString() => $"{Name}  |  {Summary}";
}
