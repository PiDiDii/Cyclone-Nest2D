using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public sealed class PartNameColumn : DataGridTextColumn
{
    protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
    {
        var text = (TextBlock)base.GenerateElement(cell, dataItem);
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(PartItem.DisplayName)));
        text.SetBinding(ToolTipService.ToolTipProperty, new Binding(nameof(PartItem.FullNameHint)));
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        return text;
    }
}
