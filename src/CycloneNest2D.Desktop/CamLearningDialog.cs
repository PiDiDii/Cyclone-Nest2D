using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal enum CamLearningAction { Record, Suggest }

internal sealed class CamLearningDialog : Window
{
    private readonly TextBox _machine = new() { MaxLength = 100, Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBox _seconds = new() { Margin = new Thickness(0, 4, 0, 8) };
    private readonly CheckBox _confirmed = new()
    {
        Content = "Đã chạy một tấm đúng kế hoạch đang hiển thị và đúng công nghệ này.",
        Margin = new Thickness(0, 2, 0, 10)
    };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly CamEditor _editor;
    private readonly string _technology;
    private readonly IReadOnlyList<CamObservation> _rows;

    public CamLearningAction Action { get; private set; }
    public CamLearningScope? Scope { get; private set; }
    public double Seconds { get; private set; }
    public CamLearningAssessment? Assessment { get; private set; }

    public CamLearningDialog(Window owner, CamEditor editor, string technology,
        IReadOnlyList<CamObservation> rows, string path)
    {
        Owner = owner;
        _editor = editor;
        _technology = technology;
        _rows = rows;
        Title = "Dữ liệu và gợi ý AI";
        Width = 540;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(20) };
        Content = panel;
        void Label(string text) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        Label($"{editor.Material} · {editor.Thickness:0.###} mm");
        Label("Mã máy dùng để nhóm dữ liệu");
        panel.Children.Add(_machine);
        _machine.Text = rows.OrderByDescending(r => r.RecordedAt).FirstOrDefault()?.Scope.Machine ?? "";
        Label("Thời gian thực tế cho một tấm (giây, gồm cắt, đục và chạy không; bỏ thời gian gá).");
        panel.Children.Add(_seconds);
        panel.Children.Add(_confirmed);
        Label("Dữ liệu lưu trên máy này. Mỗi lần ghi gắn với kế hoạch đang hiển thị.");
        Label(path);
        panel.Children.Add(_status);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        Button AddButton(string text, Action action)
        {
            var button = new Button { Content = text, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(5, 3, 0, 0) };
            button.Click += (_, _) => action();
            buttons.Children.Add(button);
            return button;
        }
        AddButton("Ghi thời gian", Record);
        AddButton("Tìm gợi ý", Suggest);
        AddButton("Đóng", () => Close()).IsCancel = true;
        panel.Children.Add(buttons);
        UpdateStatus();
    }

    private CamLearningScope? CurrentScope()
    {
        var scope = CamLearningScope.Create(_machine.Text, _editor.Material, _editor.Thickness, _technology);
        if (scope.IsValid) return scope;
        _status.Text = "Nhập mã máy và kiểm tra vật liệu, độ dày, công nghệ.";
        return null;
    }

    private void UpdateStatus()
    {
        if (string.IsNullOrWhiteSpace(_machine.Text)) { _status.Text = "Nhập mã máy để kiểm tra dữ liệu."; return; }
        var scope = CurrentScope();
        if (scope == null) return;
        var assessment = CamLearning.Assess(scope, _rows);
        _status.Text = $"{assessment.Samples} lần chạy · {assessment.Layouts} mẫu. {assessment.Message}";
        if (assessment.ModelMae is { } mae && assessment.BaselineMae is { } baseline)
            _status.Text += $" Sai số kiểm chứng {mae:0.##} s, mức trung bình {baseline:0.##} s.";
    }

    private void Record()
    {
        var scope = CurrentScope();
        if (scope == null) return;
        if (!double.TryParse(_seconds.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ||
            !double.IsFinite(seconds) || seconds is <= 0 or > 604800 || _confirmed.IsChecked != true)
        {
            _status.Text = "Nhập thời gian hợp lệ và xác nhận kế hoạch đã chạy.";
            return;
        }
        (Scope, Seconds, Action) = (scope, seconds, CamLearningAction.Record);
        DialogResult = true;
    }

    private void Suggest()
    {
        var scope = CurrentScope();
        if (scope == null) return;
        var assessment = CamLearning.Assess(scope, _rows);
        if (assessment.Model == null) { UpdateStatus(); return; }
        (Scope, Assessment, Action) = (scope, assessment, CamLearningAction.Suggest);
        DialogResult = true;
    }
}
