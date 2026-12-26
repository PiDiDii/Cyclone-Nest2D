using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed record CamReviewIssue(string Text, CamTool? Stage = null);

/// <summary>Export exactly the layout whose CAM editor is on screen. Do not update the project or its dirty flags.</summary>
public static class NcexExportService
{
    public static IReadOnlyList<string> Check(MainViewModel model, CamEditor editor) =>
        CheckLayout(model, editor).Select(issue => issue.Text).ToArray();

    // The desktop export flow always requires a technology profile. Geometry-only
    // callers of Check / Export retain their existing contract.
    public static IReadOnlyList<CamReviewIssue> Review(MainViewModel model, CamEditor editor, NcexTechnologyProfile? profile)
    {
        var issues = CheckLayout(model, editor);
        if (profile == null) issues.Add(new("Chưa nạp công nghệ NCEX. Hãy chọn tệp tham chiếu phù hợp."));
        else if (TechnologyIssue(editor, profile) is { } problem) issues.Add(new(problem));
        return issues;
    }

    private static string? TechnologyIssue(CamEditor editor, NcexTechnologyProfile profile) =>
        profile.MarkLayer == null && editor.Paths.Any(p => p.Kind == CamPathKind.Mark)
            ? "Chọn lớp công nghệ Mark cho đường khắc trước khi xuất." : null;

    private static List<CamReviewIssue> CheckLayout(MainViewModel model, CamEditor editor)
    {
        if (!model.IsIdle || model.IsStale || model.SelectedNestingPattern is not { } pattern ||
            !ReferenceEquals(model.Cam.Editor, editor) ||
            NestingPatternGrouping.CamLayoutKey(pattern.Sheet, model.DefinitionFor(pattern.Sheet)) != editor.LayoutKey)
            return [new("Bản xếp đã thay đổi. Mở lại mẫu trong Gia công trước khi xuất NCEX.")];
        var issues = model.CheckCamPattern().Select(text => new CamReviewIssue(text)).ToList();
        issues.AddRange(editor.ReviewIssues());
        if (editor.PlanRejected && editor.Revision == 0)
            issues.Add(new("Kế hoạch đã lưu không hợp lệ. Hãy lập lại đường gia công cho mẫu này.", CamTool.Select));
        if (pattern.Sheet.Placements.Any(p => p.Shape?.MarkTexts.Count > 0))
            issues.Add(new("Có chữ khắc chưa chuyển thành đường. Hãy chuyển chữ thành nét trước khi xuất NCEX."));
        if (!double.IsFinite(pattern.Thickness) || pattern.Thickness <= 0)
            issues.Add(new("Khai báo độ dày tấm lớn hơn 0 mm trước khi xuất NCEX."));
        if (pattern.Sheets.Any(s => NestingPatternGrouping.CamLayoutKey(s.Sheet, model.DefinitionFor(s.Sheet)) != editor.LayoutKey))
            issues.Add(new("Các tấm cùng mẫu có đường nguồn hoặc thông số khác nhau. Hãy tách mẫu trước khi xuất NCEX."));
        if (editor.Simulation.Moves.Count == 0) issues.Add(new("Không có đường cắt hoặc khắc.", CamTool.Select));
        return issues;
    }

    public static string ValidateDestination(string path, params string?[] references)
    {
        if (string.IsNullOrWhiteSpace(path) || !string.Equals(Path.GetExtension(path), ".ncex", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Chọn tên tệp có phần mở rộng .ncex.");
        var fullPath = Path.GetFullPath(path);
        if (references.Any(reference => !string.IsNullOrWhiteSpace(reference) &&
            string.Equals(Path.GetFullPath(reference), fullPath, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Không ghi đè tệp công nghệ tham chiếu. Hãy chọn tên hoặc thư mục khác.");
        return fullPath;
    }

    public static void Export(MainViewModel model, CamEditor editor, string path, bool overwrite,
        NcexTechnologyProfile? profile = null)
    {
        path = ValidateDestination(path);
        var issues = Check(model, editor);
        if (issues.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, issues.Take(5)));
        if (profile != null && TechnologyIssue(editor, profile) is { } problem)
            throw new InvalidDataException(problem);
        var drawing = NcexLayout.Build(model.SelectedNestingPattern!, editor);
        ProjectStore.WriteAtomically(path, temp =>
        {
            using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            drawing.Write(stream, profile);
            stream.Flush(flushToDisk: true);
        }, overwrite);
    }
}
