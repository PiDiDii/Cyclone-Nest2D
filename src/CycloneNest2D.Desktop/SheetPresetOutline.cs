using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CycloneNest2D.Desktop;

public sealed class SheetPresetOutline : Shape
{
    public static readonly DependencyProperty SheetLengthProperty = DependencyProperty.Register(
        nameof(SheetLength), typeof(double), typeof(SheetPresetOutline),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SheetWidthProperty = DependencyProperty.Register(
        nameof(SheetWidth), typeof(double), typeof(SheetPresetOutline),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public double SheetLength
    {
        get => (double)GetValue(SheetLengthProperty);
        set => SetValue(SheetLengthProperty, value);
    }

    public double SheetWidth
    {
        get => (double)GetValue(SheetWidthProperty);
        set => SetValue(SheetWidthProperty, value);
    }

    protected override Geometry DefiningGeometry
    {
        get
        {
            double length = SheetLength;
            double width = SheetWidth;
            if (!double.IsFinite(length) || !double.IsFinite(width) || length <= 0 || width <= 0)
                return Geometry.Empty;

            double longestSide = Math.Max(length, width);
            return new RectangleGeometry(new Rect(0, 0, length / longestSide, width / longestSide));
        }
    }
}
