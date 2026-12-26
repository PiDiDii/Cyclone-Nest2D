namespace CycloneNest2D.UI;

public sealed partial class CamEditor
{
    public bool HasCustomOrder => !Paths.SequenceEqual(_original, ReferenceEqualityComparer.Instance);

    public void ResetOrder() => Commit([], _original);

    public bool SelectedOrderLocked => _selected != null && _edits[_selected.Id].OrderLocked;
    public bool SelectedStartLocked => _selected != null && _edits[_selected.Id].StartLocked;

    public void LockSelectedOrder(bool locked)
    {
        if (_selected != null) Commit([_edits[_selected.Id] with { OrderLocked = locked }]);
    }

    public void LockSelectedStart(bool locked)
    {
        if (_selected != null) Commit([_edits[_selected.Id] with { StartLocked = locked }]);
    }

    public CamOptimizationRequest PrepareOptimization() =>
        new(Revision, Paths.ToArray(), new Dictionary<string, CamPathEdit>(_edits, StringComparer.Ordinal),
            EnabledEdges.ToArray(), Width, Height);

    public bool ApplyOptimization(CamOptimizationResult result)
    {
        if (result.Revision != Revision)
        {
            Error = "Đường gia công đã thay đổi. Hãy tối ưu lại.";
            return false;
        }
        if (!result.Changed) return false;
        return Commit(result.Edits.Values, result.Paths);
    }

    // Synchronous entry point for callers that do not need a preview.
    public void AutoOrder() => ApplyOptimization(CamOptimizer.Run(PrepareOptimization(), CamOptimizationMode.Quick));
}
