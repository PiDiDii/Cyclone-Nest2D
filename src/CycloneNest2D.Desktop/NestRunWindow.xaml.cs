using System.Globalization;
using System.Windows;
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
        _settings.Margin = margin;
        _settings.Spacing = gap;
        _settings.SearchMode = mode.Mode;
        _settings.Direction = direction.Direction;
        DialogResult = true;
    }

    private static bool TryDistance(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value) && value >= 0;
}
