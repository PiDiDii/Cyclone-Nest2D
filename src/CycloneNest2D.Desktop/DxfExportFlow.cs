using System.Windows;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal static class DxfExportFlow
{
    public static void Open(Window owner, MainViewModel model)
    {
        if (!model.IsIdle) return;
        if (model.GetDxfExportBlockReason() is { } reason)
        {
            MessageBox.Show(owner, reason, "Không thể xuất DXF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (model.SelectedSheetGroup is not { } group)
        {
            MessageBox.Show(owner, "Hãy chọn nhóm vật liệu và độ dày trước khi xuất DXF.",
                "Chưa chọn nhóm", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new DxfExportDialog(model.SheetGroups.ToList(), group)
        {
            Owner = owner,
            Title = $"Xuất DXF · {group.Material} · {group.Thickness:0.###} mm"
        };
        if (dialog.ShowDialog() == true && dialog.Options is { } options)
            model.ExportDxf(options, dialog.SelectedGroup);
    }

}
