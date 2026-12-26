using System.Globalization;
using System.Windows;
using System.Windows.Input;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal enum CamLearningAction { Record, Suggest, Clear }

internal sealed partial class CamLearningDialog : Window
{
    private readonly CamEditor _editor;
    private readonly string _technology;
    private readonly IReadOnlyList<CamObservation> _rows;
    private CancellationTokenSource? _assessment;

    internal CamLearningAction Action { get; private set; }
    internal CamLearningScope? Scope { get; private set; }
    internal double Seconds { get; private set; }
    internal CamLearningAssessment? Assessment { get; private set; }

    internal CamLearningDialog(Window owner, CamEditor editor, CamNcexTechnology technology,
        IReadOnlyList<CamObservation> rows, string path)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 36);
        UiMotion.AnimateDialog(this);
        (_editor, _technology, _rows) = (editor, technology.Key, rows);
        ContextLabel.Text = $"{editor.Material} · {editor.Thickness:0.###} mm · {technology.Layers}";
        ContextLabel.ToolTip = technology.Path;
        LocationLabel.Text = path;
        Machine.Text = rows.MaxBy(row => row.RecordedAt)?.Scope.Machine ?? "";
        Machine.TextChanged += (_, _) => UpdateScope();
        Closed += (_, _) => _assessment?.Cancel();
        FocusManager.SetFocusedElement(this, Machine);
        ClearHistory.IsEnabled = rows.Count > 0;
        UpdateScope();
    }

    private async void UpdateScope()
    {
        _assessment?.Cancel();
        Assessment = null;
        Suggest.IsEnabled = false;
        Error.Visibility = Visibility.Collapsed;
        var scope = CamLearningScope.Create(Machine.Text, _editor.Material, _editor.Thickness, _technology);
        Scope = scope.IsValid ? scope : null;
        var rows = _rows.Where(r => r.Scope == scope).ToArray();
        SampleCount.Text = rows.Length.ToString();
        LayoutCount.Text = rows.Select(r => r.Layout).Distinct().Count().ToString();
        MeanSeconds.Text = rows.Length == 0 ? "—" : $"{rows.Average(r => r.Seconds):N2} giây";
        History.Visibility = rows.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Recent.ItemsSource = rows.OrderByDescending(r => r.RecordedAt).Take(5).Select(r => new
        {
            When = r.RecordedAt.ToLocalTime().ToString("dd/MM/yy HH:mm"),
            Travel = r.Metrics.Travel.ToString("N2"),
            Cutting = r.Metrics.Cutting.ToString("N2"),
            r.Metrics.Pierces,
            Seconds = r.Seconds.ToString("N2")
        }).ToArray();
        if (Scope == null)
        {
            Status.Text = string.IsNullOrWhiteSpace(Machine.Text) ? "Nhập mã máy để kiểm tra dữ liệu."
                : "Kiểm tra mã máy, vật liệu, độ dày và công nghệ.";
            return;
        }

        using var cancel = new CancellationTokenSource();
        _assessment = cancel;
        Status.Text = "Đang kiểm tra dữ liệu…";
        try
        {
            await Task.Delay(160, cancel.Token);
            var assessment = await Task.Run(() => CamLearning.Assess(scope, rows), cancel.Token);
            if (cancel.IsCancellationRequested) return;
            Assessment = assessment;
            Status.Text = assessment.Message;
            if (assessment.ModelMae is { } mae && assessment.BaselineMae is { } baseline)
                Status.Text += $" Sai số kiểm chứng: {mae:0.##} giây với mô hình, {baseline:0.##} giây khi dùng giá trị trung bình.";
            Suggest.IsEnabled = assessment.Model != null;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_assessment, cancel)) _assessment = null;
        }
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (Scope == null) { Machine.Focus(); return; }
        if (!double.TryParse(SecondsBox.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            || !double.IsFinite(seconds) || seconds is <= 0 or > 604800 || Confirmed.IsChecked != true)
        {
            Error.Text = "Nhập thời gian dương, tối đa 604.800 giây và xác nhận đã chạy đúng kế hoạch.";
            Error.Visibility = Visibility.Visible;
            Error.BringIntoView();
            return;
        }
        Seconds = seconds;
        Action = CamLearningAction.Record;
        DialogResult = true;
    }

    private void Suggest_Click(object sender, RoutedEventArgs e)
    {
        if (Scope == null || Assessment?.Model == null) return;
        Action = CamLearningAction.Suggest;
        DialogResult = true;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0 || !ConfirmationDialog.ConfirmDestructive(this, "Xóa toàn bộ dữ liệu học trên máy?",
            $"Xóa {_rows.Count} lần chạy của tất cả máy, vật liệu và công nghệ trên máy tính này. " +
            "Thao tác này không thể hoàn tác. Các kế hoạch trong dự án được giữ nguyên.", "Xóa dữ liệu")) return;
        Action = CamLearningAction.Clear;
        DialogResult = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
