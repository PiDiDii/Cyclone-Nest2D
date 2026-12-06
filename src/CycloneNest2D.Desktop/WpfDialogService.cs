using System.IO;
using System.Windows;
using Microsoft.Win32;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public sealed class WpfDialogService : IDialogService
{
    private readonly Func<Window> _getOwner;

    public WpfDialogService(Window owner) : this(() => owner) { }

    internal WpfDialogService(Func<Window> getOwner) => _getOwner = getOwner;

    public (string Name, string Folder)? PickNewProject()
    {
        var owner = _getOwner();
        var dialog = new NewProjectWindow { Owner = owner };
        bool? accepted = ShowDimmed(owner, dialog.ShowDialog);
        return accepted == true ? dialog.Selection : null;
    }

    public SheetPreset? PickManualSheet(IReadOnlyList<SheetPreset> presets)
    {
        var dialog = new ManualSheetWindow(presets) { Owner = _getOwner() };
        return dialog.ShowDialog() == true ? dialog.Selection : null;
    }

    public string[] PickOpenFiles(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter, Multiselect = true, CheckFileExists = true };
        return d.ShowDialog(_getOwner()) == true ? d.FileNames : Array.Empty<string>();
    }

    public string? PickOpenFile(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        var owner = _getOwner();
        bool? accepted = IsProjectFilter(filter)
            ? ShowDimmed(owner, () => d.ShowDialog(owner))
            : d.ShowDialog(owner);
        return accepted == true ? d.FileName : null;
    }

    public string? PickFolder(string title)
    {
        var d = new OpenFolderDialog { Title = title };
        return d.ShowDialog(_getOwner()) == true ? d.FolderName : null;
    }

    public string? PickSaveFile(string title, string filter, string defaultName)
    {
        var d = new SaveFileDialog { Title = title, Filter = filter, FileName = defaultName };
        return PickSavePath(_getOwner(), d, IsProjectFilter(filter) ? ProjectStore.Extension : null);
    }

    internal static string? PickSavePath(Window owner, SaveFileDialog dialog, string? requiredExtension = null)
    {
        dialog.OverwritePrompt = false;
        while (dialog.ShowDialog(owner) == true)
        {
            string path = dialog.FileName;
            if (requiredExtension != null && !path.EndsWith(requiredExtension, StringComparison.OrdinalIgnoreCase))
                path += requiredExtension;
            if (!File.Exists(path) || ConfirmationDialog.ConfirmDestructive(owner, "Ghi đè tệp",
                $"Tệp \"{Path.GetFileName(path)}\" đã tồn tại. Ghi đè lên tệp này?", "Ghi đè"))
                return path;
        }
        return null;
    }

    private static bool? ShowDimmed(Window owner, Func<bool?> show) =>
        owner.Content is UIElement background ? MainWindow.ShowWithDimmedBackground(background, show) : show();

    private static bool IsProjectFilter(string filter) =>
        filter.EndsWith($"|*{ProjectStore.Extension}", StringComparison.OrdinalIgnoreCase);

    public void ShowMessage(string message) =>
        ConfirmationDialog.Inform(_getOwner(), "Thông báo", message);

    public void ShowWarning(string message) =>
        ConfirmationDialog.Warn(_getOwner(), "Cảnh báo", message);

    public void ShowError(string message) =>
        ConfirmationDialog.Error(_getOwner(), "Có lỗi", message);

    public bool Confirm(string message) =>
        ConfirmationDialog.Confirm(_getOwner(), "Xác nhận thao tác", message, "Tiếp tục");

    public bool ConfirmDestructive(string title, string message, string confirmText) =>
        ConfirmationDialog.ConfirmDestructive(_getOwner(), title, message, confirmText);

    public bool ConfirmExport(string message) =>
        ConfirmationDialog.ConfirmWarning(_getOwner(), "Bản xếp đã chỉnh sửa", message, "Xuất tiếp");
}
