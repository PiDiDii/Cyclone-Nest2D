namespace CycloneNest2D.UI;

public sealed class SelectedLayer(int sequence, string name, LayerItem[] layers) : ObservableObject
{
    public int Sequence => sequence;
    public string Name => name;
    public string Note => $"{layers.Length} chi tiết" + (Mode == null ? " · Khác nhau" : "");
    public LayerMode? Mode
    {
        get => layers.All(l => l.Mode == layers[0].Mode) ? layers[0].Mode : null;
        set
        {
            if (value is not LayerMode mode) return;
            foreach (var layer in layers)
            {
                layer.Mode = mode;
                if (layer.Mode != mode) break;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(Note));
        }
    }
}
