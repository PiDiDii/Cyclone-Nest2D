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
        if (_editor is not { } editor || _optimization != null || Window.GetWindow(this) is not { } owner) return;
        string? technology = TechnologyKeyProvider?.Invoke();
        if (technology == null)
        {
            ConfirmationDialog.Warn(owner, "Thiếu công nghệ", "Hãy nạp công nghệ NCEX trước khi ghi hoặc tìm gợi ý.");
            return;
        }
        try
        {
            var rows = CamLearningStore.Read(LearningPath);
            var dialog = new CamLearningDialog(owner, editor, technology, rows, LearningPath);
            if (dialog.ShowDialog() != true || dialog.Scope is not { } scope) return;
            var request = editor.PrepareOptimization();
            if (dialog.Action == CamLearningAction.Record)
            {
                var metrics = CamOptimizer.Measure(request.Paths, request.Edits, request.Shared);
                CamLearningStore.Append(LearningPath, new(editor.LayoutKey, scope, metrics, dialog.Seconds, DateTimeOffset.UtcNow));
                ConfirmationDialog.Inform(owner, "Đã ghi thời gian", "Đã lưu một lần chạy vào dữ liệu cục bộ.");
                return;
            }
            if (dialog.Assessment is not { Model: not null } assessment) return;
            using var cancel = new CancellationTokenSource();
            _optimization = cancel;
            QuickOptimize.IsEnabled = AdvancedOptimize.IsEnabled = AnnealOptimize.IsEnabled = LearningButton.IsEnabled = false;
            CancelOptimize.Visibility = Visibility.Visible;
            OrderLength.Text = "Đang đánh giá các phương án…";
            try
            {
                var options = await Task.Run(() => new[]
                {
                    (Name: "Tối ưu nhanh", Result: CamOptimizer.Run(request, CamOptimizationMode.Quick, cancel.Token)),
                    (Name: "Nâng cao", Result: CamOptimizer.Run(request, CamOptimizationMode.Advanced, cancel.Token)),
                    (Name: "Tìm kiếm mở rộng", Result: CamOptimizer.Run(request, CamOptimizationMode.Annealing, cancel.Token))
                }, cancel.Token);
                if (cancel.IsCancellationRequested || !IsLoaded || !ReferenceEquals(_editor, editor)) return;
                if (TechnologyKeyProvider?.Invoke() != technology)
                {
                    ConfirmationDialog.Warn(owner, "Công nghệ đã đổi", "Hãy kiểm tra lại dữ liệu và tìm gợi ý mới.");
                    return;
                }
                var best = options.Where(o => o.Result.Changed)
                    .Select(o => (o.Name, o.Result, Worth: CamLearning.IsWorthSuggesting(assessment,
                        o.Result.Before, o.Result.After, out double before, out double after), Before: before, After: after))
                    .Where(o => o.Worth).OrderBy(o => o.After).FirstOrDefault();
                if (best.Result == null)
                {
                    ConfirmationDialog.Inform(owner, "Gợi ý AI", "Chưa có phương án cải thiện đủ lớn trong phạm vi dữ liệu đã kiểm chứng.");
                    return;
                }
                string summary = $"Chiến lược · {best.Name}\n" +
                    $"Thời gian ước tính {best.Before:0.##} → {best.After:0.##} giây.\n" +
                    $"Sai số tuyệt đối trung bình khi kiểm chứng {assessment.ModelMae:0.##} giây.\n" +
                    $"Chạy không {best.Result.Before.Travel:0.##} → {best.Result.After.Travel:0.##} mm.\n\n" +
                    "Ước tính dựa trên các lần chạy đã ghi. Kiểm tra trong mô phỏng trước khi gia công.";
                if (ConfirmationDialog.Confirm(owner, "Xem xét gợi ý AI", summary, "Áp dụng") &&
                    !editor.ApplyOptimization(best.Result))
                    ConfirmationDialog.Warn(owner, "Chưa áp dụng", string.IsNullOrEmpty(editor.Error) ? "Hãy tìm gợi ý lại." : editor.Error);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            finally
            {
                _optimization = null;
                QuickOptimize.IsEnabled = AdvancedOptimize.IsEnabled = AnnealOptimize.IsEnabled = LearningButton.IsEnabled = true;
                CancelOptimize.Visibility = Visibility.Collapsed;
                if (ReferenceEquals(_editor, editor)) OrderLength.Text = $"Chạy không {editor.Simulation.TravelLength:0.##} mm.";
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException)
        {
            if (IsLoaded) ConfirmationDialog.Error(owner, "Không thể xử lý dữ liệu gia công", ex.Message);
        }
    }
}
