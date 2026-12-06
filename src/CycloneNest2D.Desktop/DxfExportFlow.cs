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
            ConfirmationDialog.Warn(owner, "Không thể xuất DXF", reason);
            return;
        }
        if (model.SelectedSheetGroup is not { } group)
        {
            ConfirmationDialog.Inform(owner, "Chưa chọn nhóm",
                "Hãy chọn nhóm vật liệu và độ dày trước khi xuất DXF.");
            return;
        }
        var dialog = new DxfExportDialog(model.SheetGroups.ToList(), group)
        {
            Owner = owner,
            Title = $"Xuất DXF · {group.Material} · {group.Thickness:0.###} mm"
        };
        if (dialog.ShowDialog() == true && dialog.Options is { } options)
            model.ExportDxf(options, dialog.SelectedGroup, dialog.AllMaterials);
    }

}
