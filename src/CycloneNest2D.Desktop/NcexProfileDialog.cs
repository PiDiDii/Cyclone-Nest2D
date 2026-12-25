using System.IO;
using System.Windows;
using System.Windows.Controls;
using CycloneNest2D.Core;

namespace CycloneNest2D.Desktop;

internal sealed class NcexProfileDialog : Window
{
    private sealed record LayerChoice(int Index, int Color)
    {
        public override string ToString() => $"Lớp {Index} · #{Color:X6}";
    }
    private readonly NcexTechnologyTemplate _template;
    private readonly ComboBox _cut = new() { MinWidth = 160, Margin = new Thickness(0, 4, 0, 12) };
    private readonly ComboBox _mark = new() { MinWidth = 160, Margin = new Thickness(0, 4, 0, 12) };
    private readonly CheckBox _confirmed = new()
    {
        Content = "Đã xác nhận công nghệ phù hợp với máy và vật liệu của mẫu này.",
        Margin = new Thickness(0, 6, 0, 14), IsChecked = false
    };
    private readonly bool _needsMark;
    public NcexTechnologyProfile? Profile { get; private set; }

    public NcexProfileDialog(Window owner, NcexTechnologyTemplate template, string context, bool needsMark)
    {
        Owner = owner;
        _template = template;
        _needsMark = needsMark;
        Title = "Ánh xạ công nghệ Bodor";
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(20) };
        Content = panel;
        panel.Children.Add(new TextBlock
        {
            Text = context + "\nChọn lớp công nghệ trong NCEX tham chiếu cho từng vai trò.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14)
        });
        panel.Children.Add(new TextBlock { Text = "Lớp cắt" });
        foreach (int i in template.UsableLayers) _cut.Items.Add(new LayerChoice(i, template.LayerColor(i)));
        panel.Children.Add(_cut);
        panel.Children.Add(new TextBlock { Text = "Lớp khắc" });
        _mark.Items.Add("Không dùng");
        foreach (int i in template.UsableLayers) _mark.Items.Add(new LayerChoice(i, template.LayerColor(i)));
        _mark.SelectedIndex = needsMark ? -1 : 0;
        panel.Children.Add(_mark);
        panel.Children.Add(_confirmed);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var accept = new Button { Content = "Dùng công nghệ", Padding = new Thickness(12, 6, 12, 6), IsDefault = true };
        var cancel = new Button { Content = "Hủy", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        accept.Click += (_, _) =>
        {
            if (_cut.SelectedItem is not LayerChoice cut || _confirmed.IsChecked != true ||
                (_needsMark && _mark.SelectedItem is not LayerChoice))
            {
                MessageBox.Show(this, "Chọn lớp và xác nhận công nghệ trước khi tiếp tục.", Title);
                return;
            }
            try
            {
                Profile = _template.Map(cut.Index, _mark.SelectedItem is LayerChoice mark ? mark.Index : null);
                DialogResult = true;
            }
            catch (InvalidDataException ex) { MessageBox.Show(this, ex.Message, Title); }
        };
        buttons.Children.Add(accept);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
    }
}
