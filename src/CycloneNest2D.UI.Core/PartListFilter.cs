using System.Globalization;

namespace CycloneNest2D.UI;

public enum PartFilterField { Name, MaterialThicknessLabel, Width, Height, Quantity, Priority, Flip, Info }

public sealed record PriorityOption(int Level, string Label)
{
    public static IReadOnlyList<PriorityOption> Choices { get; } =
        [new(5, "Rất cao"), new(4, "Cao"), new(3, "Bình thường"), new(2, "Thấp"), new(1, "Rất thấp")];
}

public sealed record PartFilterRule(string Text = "", bool ErrorsOnly = false,
    double? Min = null, double? Max = null, IReadOnlySet<string>? Values = null)
{
    public bool Active => Text.Length > 0 || ErrorsOnly || Min != null || Max != null || Values is { Count: > 0 };

    public static bool TryRange(string from, string to, out PartFilterRule range)
    {
        static bool Read(string input, out double? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(input)) return true;
            if (!double.TryParse(input.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n)) return false;
            value = n;
            return true;
        }

        range = new();
        if (!Read(from, out double? min) || !Read(to, out double? max) || min > max) return false;
        range = new(Min: min, Max: max);
        return true;
    }

    internal bool Includes(double dimension)
    {
        // Filter on the displayed dimension. The source geometry keeps its full precision.
        double mm = Math.Round(dimension, 2, MidpointRounding.AwayFromZero);
        return !(mm < Min || mm > Max);
    }
}

/// <summary>Display-only filters. They never remove or reorder the parts of a project.</summary>
public sealed class PartListFilter
{
    private readonly Dictionary<PartFilterField, PartFilterRule> _rules = [];
    public string Search { get; set; } = "";
    public bool Active => Search.Length > 0 || _rules.Count > 0;

    public PartFilterRule this[PartFilterField field]
    {
        get => _rules.TryGetValue(field, out var rule) ? rule : new();
        set
        {
            if (value.Active) _rules[field] = value;
            else _rules.Remove(field);
        }
    }

    public void Clear()
    {
        Search = "";
        _rules.Clear();
    }

    public const string Pending = "Chưa xếp", Partial = "Xếp một phần", Complete = "Đã xếp đủ";
    public const string Flipped = "Đã lật", Original = "Chưa lật";

    private static bool Has(string? value, string text) =>
        value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

    private static bool InNotes(PartItem part, string text) =>
        Has(part.Info, text) || Has(part.Error, text) || Has(part.TextInfo, text);

    public bool Matches(PartItem part)
    {
        if (Search.Length > 0 && !Has(part.Name, Search) && !Has(part.MaterialThicknessLabel, Search)
            && !Has(part.AssignedPreset?.AssignmentLabel, Search) && !InNotes(part, Search)) return false;
        foreach (var (field, rule) in _rules)
        {
            bool match = field switch
            {
                PartFilterField.Name => Has(part.Name, rule.Text),
                PartFilterField.MaterialThicknessLabel => rule.Values!.Contains(part.MaterialThicknessLabel),
                PartFilterField.Width => rule.Includes(part.Width),
                PartFilterField.Height => rule.Includes(part.Height),
                PartFilterField.Quantity => rule.Values!.Contains(part.RemainingQuantity == 0 ? Complete :
                    part.PlacedQuantity == 0 ? Pending : Partial),
                PartFilterField.Priority => rule.Values!.Contains(part.Priority.ToString(CultureInfo.InvariantCulture)),
                PartFilterField.Flip => rule.Values!.Contains(part.Flip ? Flipped : Original),
                PartFilterField.Info => (!rule.ErrorsOnly || !part.IsValid) && InNotes(part, rule.Text),
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
            if (!match) return false;
        }
        return true;
    }
}
