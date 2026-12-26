using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

/// <summary>Chỉ dùng để vẽ. Kế hoạch trong CamEditor vẫn giữ nguyên cho đến khi áp dụng.</summary>
internal sealed record CamOrderPreview(CamOptimizationResult Result, IReadOnlyDictionary<string, int> Numbers,
    IReadOnlyList<CamMove> Travel, IReadOnlyList<CamMove> Technology)
{
    internal static CamOrderPreview Create(CamOptimizationResult result, IReadOnlyList<CamEdge> shared, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var numbers = result.Paths.Select((path, index) => (path.Id, Number: index + 1))
            .ToDictionary(item => item.Id, item => item.Number, StringComparer.Ordinal);
        var travel = new List<CamMove>();
        var technology = new List<CamMove>();
        // Giữ đúng râu của phương án có thay đổi điểm đầu/chiều đi. Không giữ toàn bộ các đoạn cắt.
        foreach (var move in CamRouting.Build(result.Paths, result.Edits, shared, token))
        {
            token.ThrowIfCancellationRequested();
            if (move.Kind == CamMotion.Travel) travel.Add(move);
            else if (move.Kind is CamMotion.LeadIn or CamMotion.LeadOut or CamMotion.Joint) technology.Add(move);
        }
        return new(result, numbers, travel, technology);
    }
}
