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
    public double Ratio { get; private set; } = 0.5;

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
            new ShapeOption(StandardPartShape.Triangle, "Tam giác cân", 90, 75),
            new ShapeOption(StandardPartShape.Polygon, "Đa giác đều", 80, 80),
            new ShapeOption(StandardPartShape.RightTriangle, "Tam giác vuông", 100, 70),
            new ShapeOption(StandardPartShape.Trapezoid, "Hình thang cân", 120, 70),
            new ShapeOption(StandardPartShape.Ring, "Vành khuyên", 100, 100)
        };
        Templates.SelectionChanged += (_, _) =>
        {
            if (Templates.SelectedItem is not ShapeOption option) return;
            WidthInput.Text = option.Width.ToString(CultureInfo.CurrentCulture);
            HeightInput.Text = option.Height.ToString(CultureInfo.CurrentCulture);
            DetailInput.Text = (option.Width / 2).ToString(CultureInfo.CurrentCulture);
            RefreshPreview();
        };
        WidthInput.TextChanged += (_, _) => RefreshPreview();
        HeightInput.TextChanged += (_, _) => RefreshPreview();
        DetailInput.TextChanged += (_, _) => RefreshPreview();
        SidesInput.TextChanged += (_, _) => RefreshPreview();
        Templates.SelectedIndex = 0;
    }

    private void RefreshPreview()
    {
        if (Templates.SelectedItem is not ShapeOption option) return;
        Shape = option.Shape;
        bool diameter = PartItem.UsesDiameter(Shape);
        bool hasDetail = Shape is StandardPartShape.Trapezoid or StandardPartShape.Ring;
        WidthLabel.Content = Shape switch
        {
            StandardPartShape.Ring => "a · Đường kính ngoài (mm)",
            StandardPartShape.Trapezoid => "a · Đáy lớn (mm)",
            _ => diameter ? "a · Đường kính (mm)" : "a · Chiều rộng (mm)"
        };
        HeightRow.Visibility = diameter ? Visibility.Collapsed : Visibility.Visible;
        DetailRow.Visibility = hasDetail ? Visibility.Visible : Visibility.Collapsed;
        DetailLabel.Content = Shape == StandardPartShape.Ring ? "b · Đường kính lỗ (mm)" : "c · Đáy nhỏ (mm)";
        SidesRow.Visibility = Shape == StandardPartShape.Polygon ? Visibility.Visible : Visibility.Collapsed;

        string error = "";
        double height = 0;
        double detail = 0;
        int sides = 0;
        if (!TryPositive(WidthInput.Text, out double width) || (!diameter && !TryPositive(HeightInput.Text, out height)))
            error = "Nhập kích thước lớn hơn 0 mm.";
        else if (Shape == StandardPartShape.Polygon && (!int.TryParse(SidesInput.Text, out sides) || sides is < 3 or > 24))
            error = "Nhập số cạnh từ 3 đến 24.";
        else if (hasDetail && (!TryPositive(DetailInput.Text, out detail) || detail >= width))
            error = "Kích thước phụ phải lớn hơn 0 và nhỏ hơn a.";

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
        Ratio = hasDetail ? detail / width : 0.5;
        Preview.Part = PartItem.NewTemplate(option.Label, Shape, ShapeWidth, ShapeHeight, Sides, ratio: Ratio);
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
