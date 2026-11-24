using System.Windows;
using Microsoft.Win32;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public sealed class WpfDialogService : IDialogService
{
    private readonly Window _owner;
    public WpfDialogService(Window owner) => _owner = owner;

    public (string Name, string Folder)? PickNewProject()
    {
        var dialog = new NewProjectWindow { Owner = _owner };
        bool? accepted = _owner is MainWindow main ? main.ShowWithDimmedBackground(dialog) : dialog.ShowDialog();
        return accepted == true ? dialog.Selection : null;
    }

    public SheetPreset? PickManualSheet(IReadOnlyList<SheetPreset> presets)
    {
        var dialog = new ManualSheetWindow(presets) { Owner = _owner };
        return dialog.ShowDialog() == true ? dialog.Selection : null;
    }

    public string[] PickOpenFiles(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter, Multiselect = true, CheckFileExists = true };
        return d.ShowDialog(_owner) == true ? d.FileNames : Array.Empty<string>();
    }

    public string? PickOpenFile(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        bool? accepted = _owner is MainWindow main && filter.EndsWith("|*.nest2d", StringComparison.OrdinalIgnoreCase)
            ? main.ShowWithDimmedBackground(() => d.ShowDialog(_owner))
            : d.ShowDialog(_owner);
        return accepted == true ? d.FileName : null;
    }

    public string? PickFolder(string title)
    {
        var d = new OpenFolderDialog { Title = title };
        return d.ShowDialog(_owner) == true ? d.FolderName : null;
    }

    public string? PickSaveFile(string title, string filter, string defaultName)
    {
        var d = new SaveFileDialog { Title = title, Filter = filter, FileName = defaultName, OverwritePrompt = true };
        return d.ShowDialog(_owner) == true ? d.FileName : null;
    }

    public void ShowMessage(string message) =>
        MessageBox.Show(_owner, message, "Cyclone Nest2D", MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowWarning(string message) =>
        MessageBox.Show(_owner, message, "Cyclone Nest2D", MessageBoxButton.OK, MessageBoxImage.Warning);

    public bool Confirm(string message) =>
        ConfirmationDialog.Confirm(_owner, "Xác nhận thao tác", message, "Tiếp tục");

    public bool ConfirmExport(string message) =>
        ConfirmationDialog.Confirm(_owner, "Bản xếp đã chỉnh sửa", message, "Xuất tiếp");
}
