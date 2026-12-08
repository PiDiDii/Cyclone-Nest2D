using System.Globalization;
using System.Windows;
using CycloneNest2D.Core;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class NestRunWindow : Window
{
    private readonly NestSettings _settings;

    public NestRunWindow(Window owner, NestSettings settings)
    {
        InitializeComponent();
        Owner = owner;
        FontFamily = ThemePalette.AppFontFamily;
        UiMotion.AnimateDialog(this);
        _settings = settings;
        MarginInput.Text = settings.Margin.ToString(CultureInfo.CurrentCulture);
        GapInput.Text = settings.Spacing.ToString(CultureInfo.CurrentCulture);
        ModeInput.ItemsSource = NestSettings.SearchModes;
        ModeInput.SelectedValue = settings.SearchMode;
        DirectionInput.ItemsSource = NestSettings.Directions;
        DirectionInput.SelectedValue = settings.Direction;
        AllowRotationInput.IsChecked = settings.AllowRotation;
        RotationInput.ItemsSource = NestSettings.RotationSteps.Append(settings.RotationStep).Distinct().OrderDescending();
        RotationInput.SelectedItem = settings.RotationStep;
        TargetInput.Text = settings.TargetUtilizationPercent.ToString(CultureInfo.CurrentCulture);
        SheetLimitInput.Text = settings.MaxSheetsPerMaterial.ToString(CultureInfo.CurrentCulture);
        AllowHolesInput.IsChecked = settings.AllowPartInHole;
        SecondsInput.Text = settings.MaxSeconds.ToString(CultureInfo.CurrentCulture);
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        if (!TryDistance(MarginInput.Text, out double margin) || !TryDistance(GapInput.Text, out double gap))
        {
            ErrorMessage.Text = "Lề và khe hở phải là số hữu hạn lớn hơn hoặc bằng 0.";
            return;
        }
        if (2 * margin >= Math.Min(_settings.SheetWidth, _settings.SheetHeight))
        {
            ErrorMessage.Text = "Lề quá lớn so với kích thước tấm.";
            return;
        }
        if (ModeInput.SelectedItem is not SearchModeOption mode || DirectionInput.SelectedItem is not DirectionOption direction) return;
        if (!TryDistance(SecondsInput.Text, out double seconds) || seconds is < 0.5 or > 3600 ||
            !TryDistance(TargetInput.Text, out double target) || target > 100 ||
            !int.TryParse(SheetLimitInput.Text, out int sheetLimit) || sheetLimit < 0 ||
            RotationInput.SelectedItem is not double rotation)
        {
            AdvancedOptions.IsExpanded = true;
            ErrorMessage.Text = "Nhập thời gian từ 0,5 đến 3600 giây, hiệu suất từ 0 đến 100% và số tấm là số nguyên không âm.";
            return;
        }
        _settings.AllowRotation = AllowRotationInput.IsChecked == true;
        _settings.RotationStep = rotation;
        _settings.MaxSeconds = seconds;
        _settings.TargetUtilizationPercent = target;
        _settings.MaxSheetsPerMaterial = sheetLimit;
        _settings.AllowPartInHole = AllowHolesInput.IsChecked == true;
        _settings.Margin = margin;
        _settings.Spacing = gap;
        _settings.SearchMode = mode.Mode;
        _settings.Direction = direction.Direction;
        DialogResult = true;
    }

    private void UpdateBudget(object sender, RoutedEventArgs e)
    {
        if (BudgetText == null || SecondsInput == null) return;
        if (ModeInput.SelectedItem is not SearchModeOption mode ||
            !TryDistance(SecondsInput.Text, out double seconds) || seconds is < 0.5 or > 3600)
        {
            BudgetText.Text = "";
            return;
        }
        double limit = mode.Mode == NestSearchMode.Fast ? Math.Min(seconds, NestOptions.FastMaxSeconds) : seconds;
        BudgetText.Text = $"Ngân sách tìm kiếm lần này · {limit:0.##} giây";
    }

    private static bool TryDistance(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value) && value >= 0;
}
