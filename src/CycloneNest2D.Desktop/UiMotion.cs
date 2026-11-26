using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CycloneNest2D.Desktop;

internal static class UiMotion
{
    private static bool IsEnabled => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    public static void PageEntered(UIElement element) => FadeIn(element, 0.74, 140);

    public static void AnimateDialog(Window dialog)
    {
        dialog.Loaded += OnDialogLoaded;
    }

    private static void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window dialog) return;
        dialog.Loaded -= OnDialogLoaded;
        if (dialog.Content is UIElement content)
            FadeIn(content, 0.72, 180);
    }

    public static void ToastLoaded(FrameworkElement toast)
    {
        if (!IsEnabled) return;
        var offset = new TranslateTransform();
        toast.RenderTransform = offset;
        offset.BeginAnimation(TranslateTransform.XProperty, Entrance(14, 0, 190));
        FadeIn(toast, 0.2, 190);
    }

    private static void FadeIn(UIElement element, double from, int milliseconds)
    {
        if (!IsEnabled) return;
        var target = (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);
        element.BeginAnimation(UIElement.OpacityProperty, Entrance(from * target, target, milliseconds));
    }

    private static DoubleAnimation Entrance(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
}
