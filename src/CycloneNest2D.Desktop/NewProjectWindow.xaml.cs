using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace CycloneNest2D.Desktop;

public partial class NewProjectWindow : Window
{
    public NewProjectWindow()
    {
        InitializeComponent();
        UiMotion.AnimateDialog(this);
    }

    internal (string Name, string Folder)? Selection { get; private set; }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Chọn thư mục lưu dự án" };
        string folder = FolderBox.Text.Trim();
        if (Path.IsPathFullyQualified(folder) && Directory.Exists(folder)) picker.InitialDirectory = folder;
        if (MainWindow.ShowWithDimmedBackground((UIElement)Content, () => picker.ShowDialog(this)) != true) return;
        FolderBox.Text = picker.FolderName;
        ValidationText.Visibility = Visibility.Collapsed;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        string name = ProjectNameBox.Text.Trim();
        string folder = FolderBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("Hãy nhập tên dự án.");
            ProjectNameBox.Focus();
            return;
        }
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
        {
            ShowError("Hãy nhập hoặc chọn đường dẫn đến một thư mục có sẵn.");
            FolderBox.Focus();
            return;
        }

        Selection = (name, folder);
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
    }
}
