namespace CycloneNest2D.UI;

/// <summary>Tracks the range of zoom levels that produces exactly the same visible holes on a page.</summary>
public sealed class ReportPreviewDetail(double pixelsPerPoint)
{
    private double _minScale;
    private double _maxScale = double.PositiveInfinity;

    public bool ShowHole(double diameterInPoints)
    {
        if (diameterInPoints <= 0) return true;
        double threshold = 1.5 / diameterInPoints;
        if (pixelsPerPoint >= threshold)
        {
            _minScale = Math.Max(_minScale, threshold);
            return true;
        }
        _maxScale = Math.Min(_maxScale, threshold);
        return false;
    }

    public bool CanReuse(double scale) => scale >= _minScale && scale < _maxScale;
}
