using System.ComponentModel;
using System.Globalization;

namespace CycloneNest2D.UI;

/// <summary>Sắp xếp trong bảng chi tiết. Các dòng bằng nhau luôn giữ STT gốc.</summary>
public sealed class PartListSort(PartFilterField field, ListSortDirection direction) : Comparer<PartItem>
{
    private readonly CompareInfo _culture = CultureInfo.CurrentCulture.CompareInfo;
    public PartFilterField Field { get; } = field;
    public ListSortDirection Direction { get; } = direction;

    // Mã T2 đứng trước T10, kể cả khi có nhiều cụm số trong một tên.
    private int CompareText(string left, string right) =>
        _culture.Compare(left, right, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    public override int Compare(PartItem? left, PartItem? right)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left == null) return -1;
        if (right == null) return 1;
        var (a, b) = Direction == ListSortDirection.Ascending ? (left, right) : (right, left);
        int order = Field switch
        {
            PartFilterField.Name => CompareText(a.DisplayName, b.DisplayName),
            PartFilterField.MaterialThicknessLabel => CompareText(a.Material, b.Material),
            PartFilterField.Width => a.Width.CompareTo(b.Width),
            PartFilterField.Height => a.Height.CompareTo(b.Height),
            PartFilterField.Quantity => a.Quantity.CompareTo(b.Quantity),
            PartFilterField.Priority => a.Priority.CompareTo(b.Priority),
            PartFilterField.Flip => a.Flip.CompareTo(b.Flip),
            PartFilterField.Info => CompareText(a.Info, b.Info),
            _ => throw new ArgumentOutOfRangeException(nameof(Field))
        };
        if (order == 0 && Field == PartFilterField.MaterialThicknessLabel)
            order = a.Thickness.CompareTo(b.Thickness);
        return order != 0 ? order : left.Sequence.CompareTo(right.Sequence);
    }
}
