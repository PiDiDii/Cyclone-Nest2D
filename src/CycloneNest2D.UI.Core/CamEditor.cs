namespace CycloneNest2D.UI;

public enum CamTool { Select, Joints, Leads, Edges, Order, Simulation }
public enum CamScope { Path, Part, Identical, SameAngle, Sheet }

/// <summary>Chỉnh đường trên một mẫu tấm. Không thay đổi placement hoặc dữ liệu DXF.</summary>
public sealed partial class CamEditor : ObservableObject
{
    private sealed record State(IReadOnlyList<CamPath> Paths, Dictionary<string, CamPathEdit> Edits,
        IReadOnlyList<CamEdge> Shared, double Kerf, CamPath Focus);
    private readonly List<State> _undo = [];
    private readonly Stack<State> _redo = [];
    private Dictionary<string, CamPathEdit> _edits;
    private readonly IReadOnlyList<CamPath> _original;
    private readonly Dictionary<string, CamPath> _lookup;
    private CamSimulation? _simulation;
    private Dictionary<string, int>? _pathNumbers;
    private CamTool _tool;
    private int _selectedJoint = -1;
    private CamEdge? _selectedEdge;
    private string _error = "";
    private IReadOnlyList<CamEdge>? _edges;
    private CamPath? _selected;
    private int _index;
    private int _playIndex;
    private bool _pickingStart;
    private bool _showOrder;

    internal CamEditor(string key, double width, double height, IReadOnlyList<CamPath> paths, CamPlan? saved)
    {
        if (paths.Count == 0) throw new InvalidDataException("Mẫu chưa có đường để gia công.");
        LayoutKey = key;
        Width = width;
        Height = height;
        _original = paths;
        Paths = paths;
        _edits = paths.ToDictionary(p => p.Id, p => new CamPathEdit(p.Id, 0, false));
        _lookup = paths.ToDictionary(p => p.Id);
        if (saved != null) PlanRejected = !Restore(saved);
        _index = Paths.ToList().FindIndex(p => p.Kind == CamPathKind.Outer);
        if (_index < 0) _index = 0;
        _selected = Paths[_index];
        Summary = $"{paths.Count(p => p.Kind == CamPathKind.Mark)} khắc   ·   " +
                  $"{paths.Count(p => p.Kind == CamPathKind.Hole)} lỗ   ·   " +
                  $"{paths.Count(p => p.Kind == CamPathKind.Outer)} biên ngoài";
    }

    private bool Restore(CamPlan plan)
    {
        if (!CamPlanStorage.IsValid(plan) || plan.LayoutKey != LayoutKey || plan.Paths.Count != Paths.Count) return false;
        var edits = new Dictionary<string, CamPathEdit>();
        var order = new CamPath[Paths.Count];
        for (int i = 0; i < Paths.Count; i++)
        {
            var edit = plan.Paths[i];
            if (!_lookup.TryGetValue(edit.Id, out var path) ||
                (!path.IsClosed && edit.Start != (edit.Reversed ? 1 : 0))) return false;
            order[i] = path;
            edits.Add(edit.Id, edit);
        }
        var ids = plan.SharedEdges?.ToHashSet() ?? [];
        CamEdge[] shared = ids.Count == 0 ? [] : Edges.Where(e => ids.Contains(e.Id)).ToArray();
        if (shared.Length != ids.Count || Validate(order, edits, shared, order) != null) return false;
        Paths = order;
        _edits = edits;
        EnabledEdges = shared;
        Kerf = plan.Kerf;
        return true;
    }

    public CamTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            PickingStart = false;
            Error = "";
            if (value == CamTool.Edges) SelectedEdge ??= Edges.FirstOrDefault();
            if (value == CamTool.Order) ShowOrder = true;
            _playIndex = 0;
            Set(ref _tool, value);
            NotifyDisplay();
            OnPropertyChanged(nameof(Editing));
            OnPropertyChanged(nameof(CanPickStart));
            OnPropertyChanged(nameof(Hint));
        }
    }
    public string Error { get => _error; set => Set(ref _error, value); }
    public double JointWidth { get; set; } = 0.5;
    public int SelectedJoint { get => _selectedJoint; set => Set(ref _selectedJoint, value); }
    public CamEdge? SelectedEdge { get => _selectedEdge; set => Set(ref _selectedEdge, value); }
    public IReadOnlyList<CamEdge> Edges => _edges ??= CamRouting.FindEdges(_original);
    public IReadOnlyList<CamEdge> EnabledEdges { get; private set; } = [];
    public double Kerf { get; private set; }
    public IReadOnlyDictionary<string, CamPathEdit> Edits => _edits;
    public CamSimulation Simulation => _simulation ??= new(CamRouting.Build(Paths, Edits, EnabledEdges));
    public string Material { get; init; } = "";
    public double Thickness { get; init; }
    public string LayoutKey { get; }
    public double Width { get; }
    public double Height { get; }
    public string Summary { get; }
    public bool PlanRejected { get; }
    public IReadOnlyList<CamPath> Paths { get; private set; }
    public IReadOnlyDictionary<string, int> PathNumbers => _pathNumbers ??=
        Paths.Select((p, i) => (p.Id, Number: i + 1)).ToDictionary(x => x.Id, x => x.Number);
    public int Revision { get; private set; }
    public bool ShowOrder { get => _showOrder; set => Set(ref _showOrder, value); }
    public bool PickingStart
    {
        get => _pickingStart;
        set
        {
            if (Set(ref _pickingStart, value && CanPickStart)) OnPropertyChanged(nameof(Hint));
        }
    }

    public CamPath? Selected
    {
        get => _selected;
        set
        {
            if (value == null || ReferenceEquals(value, _selected)) return;
            int index = 0;
            while (index < Paths.Count && !ReferenceEquals(Paths[index], value)) index++;
            if (index == Paths.Count) return;
            PickingStart = false;
            _index = index;
            _selected = value;
            SelectedJoint = -1;
            Error = "";
            NotifySelection();
        }
    }

    public int Sequence => _index + 1;
    public bool Editing => Tool != CamTool.Simulation;
    public int DisplaySequence => Editing ? Sequence : _playIndex + 1;
    public CamPath? DisplayPath
    {
        get => Editing ? Selected : Paths[_playIndex];
        set { if (Editing) Selected = value; }
    }

    // Keep the editing selection intact while the path list follows playback.
    public void TrackPlayback(int index)
    {
        if (Editing || index == _playIndex || index < 0 || index >= Paths.Count) return;
        _playIndex = index;
        NotifyDisplay();
    }

    private void NotifyDisplay()
    {
        OnPropertyChanged(nameof(DisplayPath));
        OnPropertyChanged(nameof(DisplaySequence));
    }
    public bool CanUndo => _undo.Count != 0;
    public bool CanRedo => _redo.Count != 0;
    public bool CanPickStart => Tool != CamTool.Simulation && _selected?.IsClosed == true;
    public bool CanMoveUp => _index > 0 && Paths[_index - 1].Kind == _selected?.Kind;
    public bool CanMoveDown => _index + 1 < Paths.Count && Paths[_index + 1].Kind == _selected?.Kind;
    public bool CanReset => _selected != null && (Reversed(_selected) || StartOf(_selected) != 0);
    public bool Reversed(CamPath path) => _edits[path.Id].Reversed;
    public double StartOf(CamPath path) => _edits[path.Id].Start;
    public string Direction => _selected != null && Reversed(_selected) ? "Đã đảo chiều" : "Theo bản vẽ";
    public string Hint => PickingStart ? "Bấm lên đường đang chọn để đặt điểm đầu. Nhấn Esc để hủy."
        : Tool == CamTool.Joints ? "Chọn đường cắt rồi bấm lên biên để thêm M-Joint. Kéo điểm màu cam để dời, bấm phải để xóa."
        : Tool == CamTool.Leads ? "Chọn lỗ hoặc biên ngoài. Đặt điểm đầu trên biên hoặc dùng Tìm điểm phù hợp."
        : Tool == CamTool.Edges ? "Bấm vào nét xanh ngọc để chọn. Nét đứt là cạnh có thể ghép, nét liền là cạnh đã ghép."
        : Tool == CamTool.Order ? "Chọn đường rồi dùng mũi tên hoặc nhập số thứ tự mới trong cùng nhóm."
        : Tool == CamTool.Simulation ? "Mô phỏng hình học từ gốc tấm. Nét hồng là chạy không cắt, màu cam là đoạn giữ phôi."
        : !CanPickStart ? "Nét hở bắt đầu ở một trong hai đầu mút. Đảo chiều để đổi điểm đầu."
        : "Bấm vào đường để chọn. Nhấp đúp để phóng tới đường đó.";
    public string StartLabel
    {
        get
        {
            if (_selected == null) return "";
            var p = CamGeometry.PointAt(_selected, StartOf(_selected));
            return $"X {p.X:0.###}   Y {p.Y:0.###} mm";
        }
    }

    public void SetStart(double fraction)
    {
        if (_selected is not { IsClosed: true } path || !(fraction is >= 0 and <= 1)) return;
        Commit([_edits[path.Id] with { Start = fraction == 1 ? 0 : fraction }]);
    }

    public void Reverse(CamScope scope = CamScope.Path)
    {
        Commit(Targets(scope).Select(path =>
        {
            var edit = _edits[path.Id];
            return edit with { Reversed = !edit.Reversed, Start = path.IsClosed ? edit.Start : 1 - edit.Start };
        }));
    }

    public void ResetSelected()
    {
        if (_selected != null) Commit([_edits[_selected.Id] with { Start = 0, Reversed = false }]);
    }

    public void Move(int offset)
    {
        if (offset == -1 && CanMoveUp || offset == 1 && CanMoveDown) MoveTo(Sequence + offset);
    }

    public void MoveTo(int sequence)
    {
        if (sequence < 1 || sequence > Paths.Count || Paths[sequence - 1].Kind != _selected?.Kind)
        {
            Error = "Hãy chọn số thứ tự thuộc cùng nhóm khắc, lỗ hoặc biên ngoài.";
            return;
        }
        var order = Paths.ToList();
        order.RemoveAt(_index);
        order.Insert(sequence - 1, Paths[_index]);
        Commit([], order);
    }

    private State Capture(CamPath focus) => new(Paths, _edits, EnabledEdges, Kerf, focus);

    // Immutable states share the path geometry. A batch is validated before any drawing or history changes.
    private bool Commit(IEnumerable<CamPathEdit> changes, IReadOnlyList<CamPath>? paths = null,
        IReadOnlyList<CamEdge>? shared = null, double? kerf = null)
    {
        PickingStart = false;
        Error = "";
        var changed = new List<CamPath>();
        var edits = _edits;
        foreach (var edit in changes)
        {
            var old = _edits[edit.Id];
            if (old == edit || old with { Joints = edit.Joints } == edit &&
                (old.Joints ?? []).SequenceEqual(edit.Joints ?? [])) continue;
            if (ReferenceEquals(edits, _edits)) edits = new(_edits);
            edits[edit.Id] = edit;
            changed.Add(_lookup[edit.Id]);
        }
        paths ??= Paths;
        shared ??= EnabledEdges;
        kerf ??= Kerf;
        if (!double.IsFinite(kerf.Value) || kerf < 0 || kerf > 0 && shared.Count != 0)
        {
            Error = "Chỉ ghép cạnh khi bù mạch bằng 0 mm. Hủy ghép trước khi thay đổi bù mạch.";
            return false;
        }
        if (changed.Count == 0 && paths.SequenceEqual(Paths) && shared.SequenceEqual(EnabledEdges) && kerf == Kerf)
            return true;
        if (Validate(paths, edits, shared, changed) is { } problem)
        {
            Error = problem;
            return false;
        }
        var focus = Paths[_index];
        if (_undo.Count == 30) _undo.RemoveAt(0);
        _undo.Add(Capture(focus));
        _redo.Clear();
        Replay(new State(paths, edits, shared, kerf.Value, focus));
        return true;
    }

    public void Undo()
    {
        if (!CanUndo) return;
        var state = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Push(Capture(state.Focus));
        Replay(state);
    }

    public void Redo()
    {
        if (!_redo.TryPop(out var state)) return;
        _undo.Add(Capture(state.Focus));
        Replay(state);
    }

    private void Replay(State state)
    {
        var reordered = !ReferenceEquals(Paths, state.Paths);
        Paths = state.Paths;
        if (reordered) _pathNumbers = null;
        _edits = state.Edits;
        EnabledEdges = state.Shared;
        Kerf = state.Kerf;
        _index = 0;
        while (!ReferenceEquals(Paths[_index], state.Focus)) _index++;
        _selected = state.Focus;
        _simulation = null;
        Revision++;
        SelectedJoint = -1;
        Error = "";
        PickingStart = false;
        if (reordered)
        {
            OnPropertyChanged(nameof(Paths));
            OnPropertyChanged(nameof(PathNumbers));
        }
        NotifySelection();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(EnabledEdges));
        OnPropertyChanged(nameof(Kerf));
        OnPropertyChanged(nameof(Revision));
    }

    private void NotifySelection()
    {
        NotifyDisplay();
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(Sequence));
        OnPropertyChanged(nameof(Direction));
        OnPropertyChanged(nameof(StartLabel));
        OnPropertyChanged(nameof(CanPickStart));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(SelectedOrderLocked));
        OnPropertyChanged(nameof(SelectedStartLocked));
        OnPropertyChanged(nameof(Hint));
    }

    internal CamPlan? Snapshot()
    {
        if (Kerf == 0 && EnabledEdges.Count == 0 &&
            Paths.SequenceEqual(_original, ReferenceEqualityComparer.Instance) &&
            _edits.Values.All(e => !e.Reversed && !e.OrderLocked && !e.StartLocked && e.Start == 0 && e.Joints is not { Count: > 0 } &&
                e.LeadIn == null && e.LeadOut == null)) return null;
        return new CamPlan(LayoutKey, Paths.Select(path => _edits[path.Id]).ToArray(),
            EnabledEdges.Count == 0 ? null : EnabledEdges.Select(e => e.Id).ToArray(), Kerf);
    }
}
