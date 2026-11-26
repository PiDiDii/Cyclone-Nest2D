using System.Windows;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class ManualSheetWindow : Window
{
    public ManualSheetWindow(IReadOnlyList<SheetPreset> presets)
    {
        InitializeComponent();
        UiMotion.AnimateDialog(this);
        StockBox.ItemsSource = presets;
        StockBox.SelectedIndex = 0;
    }

    public SheetPreset? Selection => StockBox.SelectedItem as SheetPreset;

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (Selection != null) DialogResult = true;
    }
}
