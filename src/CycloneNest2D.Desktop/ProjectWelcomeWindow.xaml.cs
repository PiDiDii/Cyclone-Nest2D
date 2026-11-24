using System.Windows;

namespace CycloneNest2D.Desktop;

public partial class ProjectWelcomeWindow : Window
{
    public ProjectWelcomeWindow() => InitializeComponent();

    internal bool CreateRequested { get; private set; }

    private void OpenProject_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        CreateRequested = true;
        DialogResult = false;
    }
}
