namespace CycloneNest2D.Core;

public sealed partial record CombinedDrawing
{
    private static DrawingGroup InspectGroup(int id, Bbox bounds, List<Seg> segments,
        List<DxfTextEntity> texts, IReadOnlyDictionary<string, DxfLayerColor> colors,
        List<Seg> cut, out LoopSet? loops)
    {
        static DxfShape Shape(List<Seg> lines) => new("DXF", lines, 1, new Dictionary<string, int>(), [], 0);

        loops = cut.Count == 0 ? null : ShapeOps.InspectDrawing(Shape(cut));
        string? issue = loops switch
        {
            { Reliable: true, OuterContours: 1 } => null,
            { Reliable: true, OuterContours: > 1 } => "Nhiều biên ngoài trong cùng hình",
            { Problem: { } problem } => $"Cần kiểm tra vì {problem}",
            _ => "Kiểm tra đường biên hoặc layer"
        };
        string warning = "";
        var points = loops?.IssuePoints ?? [];
        if (issue == null && loops is { DuplicateLines.Count: > 0 })
        {
            // A LINE and a polyline edge may have identical values. Only remove the
            // redundant instance from the split copy. Keep the source and Mark intact.
            var redundant = new HashSet<Seg>(loops.DuplicateLines, ReferenceEqualityComparer.Instance);
            var cleaned = cut.Where(s => !redundant.Contains(s)).ToList();
            var verified = ShapeOps.Build(Shape(cleaned));
            if (verified.Reliable && verified.OuterContours == 1 && verified.DuplicateLines.Count == 0 &&
                verified.Loops.Count == loops.Loops.Count && Math.Abs(verified.Area - loops.Area) < 1e-6)
            {
                segments.RemoveAll(redundant.Contains);
                loops = verified;
                warning = $"Bản tách đã bỏ {redundant.Count} nét cắt trùng. Kiểm tra vị trí khoanh đỏ.";
            }
            else issue = "Chưa xác minh được biên sau khi loại nét trùng";
        }
        return new DrawingGroup(id, bounds, segments, texts, colors, issue)
            { IssuePoints = points, ContourWarning = warning };
    }

    /// <summary>Đánh giá lại bảng sau chỉnh sửa, giữ lựa chọn nhập và dùng lại kết quả quét hình học.</summary>
    public void Revalidate()
    {
        var duplicateNames = Labels.GroupBy(l => l.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var duplicateShapes = Labels.Where(l => l.GroupId.HasValue).GroupBy(l => l.GroupId!.Value)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var label in Labels)
        {
            int id = label.GroupId ?? 0;
            var group = id > 0 && id <= Groups.Count ? Groups[id - 1] : null;
            string note = "";
            void Add(string text) => note = note.Length == 0 ? text : $"{note} · {text}";
            if (group == null) Add(label.Ambiguous ? "Ghép hình không duy nhất. Hãy đối chiếu toàn cảnh." : "Chưa ghép hình");
            else if (duplicateShapes.Contains(id)) Add($"Hình {id} đang ghép với nhiều nhãn");
            if (!label.Parse(out double thickness, out int quantity))
            {
                if (string.IsNullOrWhiteSpace(label.Name)) Add("Thiếu tên chi tiết");
                if (string.IsNullOrWhiteSpace(label.Material)) Add("Thiếu vật liệu");
                if (string.IsNullOrWhiteSpace(label.Thickness)) Add("Thiếu độ dày");
                else if (!double.IsFinite(thickness) || thickness <= 0) Add("Độ dày phải lớn hơn 0");
                if (string.IsNullOrWhiteSpace(label.Quantity)) Add("Thiếu số lượng");
                else if (quantity <= 0) Add("Số lượng phải là số nguyên dương");
            }
            if (duplicateNames.Contains(label.Name.Trim())) Add("Trùng mã chi tiết");
            bool outside = group != null && label.OutsideGroupId == id;
            bool labelIssue = note.Length > 0 || outside;
            if (group?.ContourIssue is { } issue) Add(issue);
            bool blocked = note.Length > 0;
            if (outside) Add("Nhãn nằm ngoài biên dạng");
            bool contourWarning = group is { ContourWarning.Length: > 0 };
            if (contourWarning) Add(group!.ContourWarning);
            label.SetReview(note, blocked, outside || contourWarning, labelIssue);
        }
    }
}
