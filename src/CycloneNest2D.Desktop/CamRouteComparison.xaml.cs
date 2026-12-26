using System.Windows.Controls;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamRouteComparison : UserControl
{
    public CamRouteComparison() => InitializeComponent();

    internal void Display(CamOptimizationResult result)
    {
        var before = result.Before;
        var after = result.After;
        double delta = after.Travel - before.Travel;
        bool same = Math.Abs(delta) < .005;
        string percent = before.Travel > 1e-7 ? $" ({Math.Abs(delta) / before.Travel:P1})" : "";
        Delta.Text = same ? "Chạy không không đổi"
            : $"{(delta < 0 ? "Giảm" : "Tăng")} {Math.Abs(delta):0.##} mm chạy không{percent}";
        DeltaBadge.SetResourceReference(Border.BackgroundProperty,
            same ? "CardBgAltBrush" : delta < 0 ? "SuccessTintBrush" : "WarningBadgeBgBrush");
        Delta.SetResourceReference(TextBlock.ForegroundProperty,
            same ? "TextSecondaryBrush" : delta < 0 ? "SuccessTextBrush" : "WarningBadgeTextBrush");
        TravelBefore.Text = $"{before.Travel:0.##} mm";
        TravelAfter.Text = $"{after.Travel:0.##} mm";
        CutBefore.Text = $"{before.Cutting:0.##} mm";
        CutAfter.Text = $"{after.Cutting:0.##} mm";
        PiercesBefore.Text = before.Pierces.ToString();
        PiercesAfter.Text = after.Pierces.ToString();
    }
}
