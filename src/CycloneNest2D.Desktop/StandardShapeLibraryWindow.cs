using System.Globalization;
using System.Windows;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class StandardShapeLibraryWindow : Window
{
    public StandardPartShape Shape { get; private set; }
    public double ShapeWidth { get; private set; }
    public double ShapeHeight { get; private set; }
    public int Sides { get; private set; }

    public StandardShapeLibraryWindow(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        FontFamily = ThemePalette.AppFontFamily;
        UiMotion.AnimateDialog(this);
        Templates.ItemsSource = new[]
        {
            new ShapeOption(StandardPartShape.Rectangle, "Chữ nhật", 100, 60),
            new ShapeOption(StandardPartShape.Circle, "Hình tròn", 80, 80),
            new ShapeOption(StandardPartShape.Triangle, "Tam giác", 90, 75),
            new ShapeOption(StandardPartShape.Polygon, "Đa giác đều", 80, 80)
        };
        Templates.SelectionChanged += (_, _) => RefreshPreview();
        WidthInput.TextChanged += (_, _) => RefreshPreview();
        HeightInput.TextChanged += (_, _) => RefreshPreview();
        SidesInput.TextChanged += (_, _) => RefreshPreview();
        Templates.SelectedIndex = 0;
    }

    private void RefreshPreview()
    {
        if (Templates.SelectedItem is not ShapeOption option) return;
        Shape = option.Shape;
        bool diameter = Shape is StandardPartShape.Circle or StandardPartShape.Polygon;
        WidthLabel.Content = diameter ? "Đường kính (mm)" : "Rộng (mm)";
        HeightRow.Visibility = diameter ? Visibility.Collapsed : Visibility.Visible;
        SidesRow.Visibility = Shape == StandardPartShape.Polygon ? Visibility.Visible : Visibility.Collapsed;

        string error = "";
        double height = 0;
        int sides = 0;
        if (!TryPositive(WidthInput.Text, out double width) || (!diameter && !TryPositive(HeightInput.Text, out height)))
            error = "Nhập kích thước lớn hơn 0 mm.";
        else if (Shape == StandardPartShape.Polygon && (!int.TryParse(SidesInput.Text, out sides) || sides is < 3 or > 24))
            error = "Nhập số cạnh từ 3 đến 24.";

        AddButton.IsEnabled = error.Length == 0;
        ErrorMessage.Text = error;
        if (!AddButton.IsEnabled)
        {
            Preview.Part = null;
            return;
        }
        ShapeWidth = width;
        ShapeHeight = diameter ? width : height;
        Sides = sides;
        Preview.Part = PartItem.NewTemplate(option.Label, Shape, ShapeWidth, ShapeHeight, Sides);
    }

    private void Add_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private static bool TryPositive(string value, out double result) =>
        double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out result)
        && double.IsFinite(result) && result > 0;

    private sealed record ShapeOption(StandardPartShape Shape, string Label, double Width, double Height)
    {
        public PartItem Sample { get; } = PartItem.NewTemplate(Label, Shape, Width, Height);
    }
}
