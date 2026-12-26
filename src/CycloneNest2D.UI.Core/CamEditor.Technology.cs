using PathPoint = (double X, double Y);

namespace CycloneNest2D.UI;

public sealed partial class CamEditor
{
    public IReadOnlyList<CamPath> Targets(CamScope scope)
    {
        var selected = Paths[_index];
        if (scope == CamScope.Path) return [selected];
        return Paths.Where(p => p.Kind == selected.Kind && scope switch
        {
            CamScope.Part => p.PartIndex == selected.PartIndex,
            CamScope.Identical or CamScope.SameAngle =>
                string.Equals(p.PartName, selected.PartName, StringComparison.OrdinalIgnoreCase) &&
                (scope != CamScope.SameAngle || Math.Abs(p.Angle - selected.Angle) < 1e-7),
            CamScope.Sheet => true,
            _ => false
        }).ToArray();
    }

    public IReadOnlyList<CamJoint> Joints => _edits[Paths[_index].Id].Joints ?? [];

    public void AddJoint(double fraction)
    {
        var edit = _edits[Paths[_index].Id];
        CamJoint[] next = [.. Joints, new(fraction == 1 ? 0 : fraction, JointWidth)];
        if (Commit([edit with { Joints = next }])) SelectedJoint = next.Length - 1;
    }

    public void MoveJoint(int index, double fraction) => ChangeJoint(index, fraction == 1 ? 0 : fraction, null);
    public void ResizeJoint(int index, double width) => ChangeJoint(index, null, width);

    private void ChangeJoint(int index, double? fraction, double? width)
    {
        if (index < 0 || index >= Joints.Count) { Error = "Chọn một M-Joint trước khi chỉnh."; return; }
        var edit = _edits[Paths[_index].Id];
        var next = Joints.ToArray();
        var old = next[index];
        next[index] = new(fraction ?? old.Fraction, width ?? old.Width);
        if (Commit([edit with { Joints = next }])) SelectedJoint = index;
    }

    public void RemoveJoint(int index)
    {
        if (index < 0 || index >= Joints.Count) return;
        var edit = _edits[Paths[_index].Id];
        var next = Joints.Where((_, i) => i != index).ToArray();
        Commit([edit with { Joints = next.Length == 0 ? null : next }]);
    }

    public void ClearJoints(CamScope scope) =>
        Commit(Targets(scope).Select(path => _edits[path.Id] with { Joints = null }));

    public void AutoJoints(CamScope scope, int count, double width, double? spacing = null)
    {
        if (spacing is { } d && (!double.IsFinite(d) || d <= 0))
        {
            Error = "Khoảng cách phải là số dương tính bằng mm.";
            return;
        }
        var changes = new List<CamPathEdit>();
        foreach (var path in Targets(scope))
        {
            var edit = _edits[path.Id];
            var amount = spacing == null ? count : Math.Ceiling(path.Length / spacing.Value);
            if (amount is < 1 or > CamTechnology.MaxJoints)
            {
                Error = $"{path.PartLabel} · Cần từ 1 đến {CamTechnology.MaxJoints} M-Joint trên mỗi đường.";
                return;
            }
            try
            {
                changes.Add(edit with { Joints = CamTechnology.Distribute(path, edit.Start, (int)amount, width, EnabledEdges) });
            }
            catch (InvalidDataException ex) { Error = $"{path.PartLabel} · {ex.Message}"; return; }
        }
        Commit(changes);
    }

    public void ApplyLeads(CamScope scope, CamLead? incoming, CamLead? outgoing, bool findStart = false)
    {
        var changes = new List<CamPathEdit>();
        foreach (var path in Targets(scope))
        {
            var edit = _edits[path.Id] with { LeadIn = incoming, LeadOut = outgoing };
            if (findStart && (incoming != null || outgoing != null))
            {
                var candidate = CandidateStarts(path, edit.Start).Select(start => edit with { Start = start })
                    .FirstOrDefault(e => CheckPath(path, e, EnabledEdges) == null &&
                        (incoming == null || outgoing == null || CheckLeadPairs([path],
                            new Dictionary<string, CamPathEdit> { [path.Id] = e }) == null));
                if (candidate == null)
                {
                    Error = $"{path.PartLabel} · Chưa tìm được điểm đầu phù hợp. Hãy giảm kích thước râu hoặc chọn thủ công.";
                    return;
                }
                edit = candidate;
            }
            changes.Add(edit);
        }
        Commit(changes);
    }

    private static IEnumerable<double> CandidateStarts(CamPath path, double start)
    {
        yield return start;
        double offset = 0;
        var sides = new List<(double Length, double Mid)>();
        for (int i = 0; i < path.Points.Count; i++)
        {
            var a = path.Points[i];
            var b = path.Points[(i + 1) % path.Points.Count];
            double length = double.Hypot(b.X - a.X, b.Y - a.Y);
            if (length > 1e-7) sides.Add((length, (offset + length / 2) / path.Length));
            offset += length;
        }
        foreach (var side in sides.OrderByDescending(s => s.Length).Take(32)) yield return side.Mid;
        for (int i = 0; i < 24; i++) yield return (i + .5) / 24;
    }

    public void ToggleEdge(double kerf)
    {
        if (SelectedEdge == null || !Edges.Contains(SelectedEdge)) { Error = "Hãy chọn cạnh chung trên bản vẽ."; return; }
        var chosen = EnabledEdges.ToList();
        if (!chosen.Remove(SelectedEdge)) chosen.Add(SelectedEdge);
        Commit([], shared: chosen, kerf: kerf);
    }

    public void SetAllEdges(bool enabled, double kerf) => Commit([], shared: enabled ? Edges : [], kerf: kerf);
    public void SetKerf(double kerf) => Commit([], kerf: kerf);

    private string? CheckPath(CamPath path, CamPathEdit edit, IReadOnlyList<CamEdge> shared) =>
        CheckPath(path, edit, shared, _original, Width, Height);

    internal static string? CheckPath(CamPath path, CamPathEdit edit, IReadOnlyList<CamEdge> shared,
        IReadOnlyList<CamPath> original, double width, double height)
    {
        if (edit.Joints is { Count: > 0 } joints && CamTechnology.CheckJoints(path, edit.Start, joints) is { } issue)
            return issue;
        if (edit.Joints is not { Count: > 0 } && edit.LeadIn == null && edit.LeadOut == null) return null;
        foreach (var edge in shared)
        {
            if (path.Id != edge.FirstId && path.Id != edge.SecondId) continue;
            double begin = path.Id == edge.FirstId ? edge.FirstOffset : edge.SecondOffset;
            double end = begin + edge.Length;
            bool TouchesShared(double fraction, double radius)
            {
                var pos = fraction * path.Length;
                return pos + radius >= begin - 1e-7 && pos - radius <= end + 1e-7 ||
                       pos + path.Length - radius <= end + 1e-7 || pos - path.Length + radius >= begin - 1e-7;
            }
            if ((edit.LeadIn != null || edit.LeadOut != null) && TouchesShared(edit.Start, 0))
                return "Điểm nối râu nằm trên cạnh chung. Hãy đổi điểm đầu.";
            if (edit.Joints?.Any(j => TouchesShared(j.Fraction, j.Width / 2)) == true)
                return "M-Joint chạm cạnh chung. Hãy dời điểm giữ phôi hoặc hủy ghép cạnh.";
        }
        return CamTechnology.CheckLeads(path, edit, original, width, height);
    }

    private string? Validate(IReadOnlyList<CamPath> order, Dictionary<string, CamPathEdit> edits,
        IReadOnlyList<CamEdge> shared, IReadOnlyList<CamPath> changed)
    {
        bool edgesChanged = !ReferenceEquals(shared, EnabledEdges);
        foreach (var path in edgesChanged ? order : changed)
            if (CheckPath(path, edits[path.Id], shared) is { } issue)
                return $"{path.PartLabel} · {issue}";
        if (edgesChanged && shared.Count > 0)
        {
            // Includes the case of three contours claiming the same physical interval.
            try { CamRouting.Build(order, edits, shared); }
            catch (InvalidDataException ex) { return ex.Message; }
        }
        if (changed.Any(p => edits[p.Id].LeadIn != null || edits[p.Id].LeadOut != null))
            return CheckLeadPairs(order, edits);
        return null;
    }

    private sealed record LeadTrace(CamPath Path, IReadOnlyList<PathPoint> Points)
    {
        public double Left { get; } = Points.Min(p => p.X);
        public double Right { get; } = Points.Max(p => p.X);
        public double Top { get; } = Points.Max(p => p.Y);
        public double Bottom { get; } = Points.Min(p => p.Y);
    }

    internal static string? CheckLeadPairs(IReadOnlyList<CamPath> order, IReadOnlyDictionary<string, CamPathEdit> edits,
        CancellationToken token = default)
    {
        var traces = new List<LeadTrace>();
        foreach (var path in order)
        {
            token.ThrowIfCancellationRequested();
            var edit = edits[path.Id];
            if (edit.LeadIn != null) traces.Add(new(path, CamTechnology.LeadPoints(path, edit, true).Reverse().ToArray()));
            if (edit.LeadOut != null) traces.Add(new(path, CamTechnology.LeadPoints(path, edit, false)));
        }
        var active = new List<LeadTrace>();
        foreach (var a in traces.OrderBy(t => t.Left))
        {
            token.ThrowIfCancellationRequested();
            active.RemoveAll(t => t.Right < a.Left - 1e-7);
            foreach (var b in active)
            {
                if (a.Top < b.Bottom - 1e-7 || b.Top < a.Bottom - 1e-7) continue;
                for (int i = 1; i < a.Points.Count; i++)
                for (int j = 1; j < b.Points.Count; j++)
                    if (CamTechnology.Touches(a.Points[i - 1], a.Points[i], b.Points[j - 1], b.Points[j],
                        i == 1 && j == 1 && a.Path.Id == b.Path.Id))
                        return a.Path.Id == b.Path.Id
                            ? $"{a.Path.PartLabel} · Râu vào và râu ra trùng hoặc giao nhau. Hãy đổi góc."
                            : $"Râu cắt của {a.Path.PartLabel} và {b.Path.PartLabel} chạm nhau. Hãy đổi điểm đầu.";
            }
            active.Add(a);
        }
        return null;
    }

    public IReadOnlyList<string> Review() => ReviewIssues().Select(issue => issue.Text).ToArray();

    internal IReadOnlyList<CamReviewIssue> ReviewIssues()
    {
        var issues = new List<CamReviewIssue>();
        if (Validate(Paths, _edits, EnabledEdges, Paths) is { } error) issues.Add(new(error, CamTool.Select));
        if (Edges.Count > EnabledEdges.Count)
            issues.Add(new($"Còn {Edges.Count - EnabledEdges.Count} đoạn cạnh trùng sẽ bị cắt hai lần. Hãy kiểm tra Chung cạnh.", CamTool.Edges));
        if (Kerf > 0) issues.Add(new($"Bù mạch {Kerf:0.###} mm chỉ dùng để kiểm tra ghép cạnh. Mô phỏng theo đường gốc.", CamTool.Edges));
        if (Paths.Any(p => p.Points.Any(pt => pt.X < -1e-7 || pt.Y < -1e-7 || pt.X > Width + 1e-7 || pt.Y > Height + 1e-7)))
            issues.Add(new("Có đường nằm ngoài tấm. Hãy kiểm tra gốc tọa độ và khổ tấm trong Nesting."));
        return issues;
    }
}
