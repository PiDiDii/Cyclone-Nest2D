using System.IO;
using System.Windows;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamTools
{
    private static string LearningPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CycloneNest2D", "CamLearning", "history.json");

    private async void Learning_Click(object sender, RoutedEventArgs e)
    {
        if (_editor is not { Tool: CamTool.Order } editor || _optimization != null || Window.GetWindow(this) is not { } owner) return;
        if (TechnologyProvider?.Invoke() is not { } profile)
        {
            OrderLength.Text = "Mở Rà soát & Xuất NCEX để nạp công nghệ trước khi ghi hoặc tìm gợi ý.";
            return;
        }
        string technology = profile.Key;
        int revision = editor.Revision;
        try
        {
            Stop();
            var rows = CamLearningStore.Read(LearningPath);
            var dialog = new CamLearningDialog(owner, editor, profile, rows, LearningPath);
            if (dialog.ShowDialog() != true) return;
            if (dialog.Action == CamLearningAction.Clear)
            {
                CamLearningStore.Clear(LearningPath, rows);
                if (_suggestionTechnology != null) ResetOptimization();
                OrderLength.Text = "Đã xóa dữ liệu học trên máy này.";
                return;
            }
            if (dialog.Scope is not { } scope || !ReferenceEquals(editor, _editor) || editor.Revision != revision ||
                editor.Tool != CamTool.Order || TechnologyProvider?.Invoke()?.Key != technology ||
                OrderModelProvider?.Invoke() is not { IsIdle: true, IsStale: false } model || !ReferenceEquals(model.Cam.Editor, editor))
            {
                OrderLength.Text = "Mẫu, kế hoạch hoặc công nghệ đã đổi. Hãy mở lại dữ liệu gia công.";
                return;
            }
            var request = editor.PrepareOptimization();
            if (dialog.Action == CamLearningAction.Record)
            {
                var metrics = CamOptimizer.Measure(request.Paths, request.Edits, request.Shared);
                CamLearningStore.Append(LearningPath, new(editor.LayoutKey, scope, metrics, dialog.Seconds, DateTimeOffset.UtcNow));
                if (_suggestionTechnology != null) ResetOptimization();
                ConfirmationDialog.Inform(owner, "Đã ghi thời gian", "Đã lưu một lần chạy vào dữ liệu cục bộ.");
                return;
            }
            if (dialog.Assessment is not { Model: not null } assessment) return;
            using var cancel = new CancellationTokenSource();
            BeginOptimization(cancel, "Đang đánh giá các phương án…");
            try
            {
                var options = await Task.Run(() => new[]
                {
                    (Name: "Tối ưu nhanh", Result: CamOptimizer.Run(request, CamOptimizationMode.Quick, cancel.Token)),
                    (Name: "Nâng cao", Result: CamOptimizer.Run(request, CamOptimizationMode.Advanced, cancel.Token)),
                    (Name: "Tìm kiếm mở rộng", Result: CamOptimizer.Run(request, CamOptimizationMode.Annealing, cancel.Token))
                }, cancel.Token);
                if (!IsCurrent(editor, request.Revision, cancel)) return;
                if (TechnologyProvider?.Invoke()?.Key != technology)
                {
                    OrderLength.Text = "Công nghệ đã đổi. Hãy kiểm tra lại dữ liệu và tìm gợi ý mới.";
                    return;
                }
                var best = options.Where(o => o.Result.Changed)
                    .Select(o => (o.Name, o.Result, Worth: CamLearning.IsWorthSuggesting(assessment,
                        o.Result.Before, o.Result.After, out double before, out double after), Before: before, After: after))
                    .Where(o => o.Worth).OrderBy(o => o.After).FirstOrDefault();
                if (best.Result == null)
                {
                    OrderLength.Text = "Chưa có phương án cải thiện đủ lớn trong phạm vi dữ liệu đã kiểm chứng.";
                    return;
                }
                var preview = await Task.Run(() => CamOrderPreview.Create(best.Result, request.Shared, cancel.Token), cancel.Token);
                if (!IsCurrent(editor, request.Revision, cancel) || TechnologyProvider?.Invoke()?.Key != technology) return;
                string summary = $"Thời gian ước tính {best.Before:0.##} → {best.After:0.##} giây.\n" +
                    $"Sai số tuyệt đối trung bình khi kiểm chứng {assessment.ModelMae:0.##} giây.\n" +
                    "Ước tính dựa trên các lần chạy đã ghi. Kiểm tra trong mô phỏng trước khi gia công.";
                DisplayOptimization(preview, $"Gợi ý AI · {best.Name} · Chưa áp dụng", summary, technology);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            finally { EndOptimization(); }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException)
        {
            if (IsLoaded) ConfirmationDialog.Error(owner, "Không thể xử lý dữ liệu gia công", ex.Message);
        }
    }
}
