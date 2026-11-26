using System.Windows;

namespace CycloneNest2D.Desktop;

public partial class ProjectWelcomeWindow : Window
{
    private readonly Func<bool> _openProject;
    private readonly Func<bool> _createProject;

    internal ProjectWelcomeWindow(Func<bool> openProject, Func<bool> createProject)
    {
        _openProject = openProject;
        _createProject = createProject;
        InitializeComponent();
        UiMotion.AnimateDialog(this);
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        if (_openProject()) DialogResult = true;
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        if (_createProject()) DialogResult = true;
    }
}
