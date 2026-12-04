using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;

namespace CycloneNest2D.Desktop;

public partial class ConfirmationDialog : Window
{
    private enum Tone { Information, Warning, Error }

    private ConfirmationDialog(Window? owner, string title, string message, Tone tone, string? confirmText)
    {
        InitializeComponent();
        UiMotion.AnimateDialog(this);
        if (owner is { IsVisible: true }) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = title;
        DialogTitle.Text = title;
        DialogMessage.Text = message;
        var (background, foreground, icon) = tone switch
        {
            Tone.Warning => ("WarningBadgeBgBrush", "WarningBadgeTextBrush", "WarningDialogIcon"),
            Tone.Error => ("DangerBtnBgBrush", "DangerTextBrush", "IcClose"),
            _ => ("AccentTintBrush", "PrimaryDarkBrush", "IcInfo")
        };
        HeaderPanel.SetResourceReference(Border.BackgroundProperty, background);
        DialogIcon.SetResourceReference(Shape.StrokeProperty, foreground);
        DialogIcon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, icon);

        bool isConfirmation = confirmText != null;
        CancelButton.Visibility = isConfirmation ? Visibility.Visible : Visibility.Collapsed;
        ConfirmButton.Content = confirmText ?? "Đóng";
        ConfirmButton.IsDefault = !isConfirmation;
        ConfirmButton.IsCancel = !isConfirmation;
        FocusManager.SetFocusedElement(this, isConfirmation ? CancelButton : ConfirmButton);
    }

    public static bool Confirm(Window owner, string title, string message, string confirmText = "Xác nhận") =>
        new ConfirmationDialog(owner, title, message, Tone.Warning, confirmText).ShowDialog() == true;

    internal static void Inform(Window? owner, string title, string message) =>
        new ConfirmationDialog(owner, title, message, Tone.Information, null).ShowDialog();

    internal static void Warn(Window? owner, string title, string message) =>
        new ConfirmationDialog(owner, title, message, Tone.Warning, null).ShowDialog();

    internal static void Error(Window? owner, string title, string message) =>
        new ConfirmationDialog(owner, title, message, Tone.Error, null).ShowDialog();

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
