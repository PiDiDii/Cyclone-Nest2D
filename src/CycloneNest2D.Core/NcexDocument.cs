using System.Globalization;
using PathPoint = (double X, double Y);

namespace CycloneNest2D.Core;

public enum NcexMoveKind { Normal, LeadIn, LeadOut }

public sealed record NcexMove(PathPoint To, NcexMoveKind Kind = NcexMoveKind.Normal,
    PathPoint? Center = null, bool Clockwise = false);

/// <summary>One uninterrupted laser-on interval. Positioning and holding gaps separate strokes.</summary>
public sealed record NcexStroke(int BaseId, int PlateId, int Layer, string PartIds,
    PathPoint Start, IReadOnlyList<NcexMove> Moves, bool Last = false);

internal static class NcexFormat
{
    public static string Number(double value)
    {
        if (!double.IsFinite(value)) throw new InvalidDataException("NCEX có giá trị không hữu hạn.");
        return value.ToString("0.##########", CultureInfo.InvariantCulture);
    }
}
