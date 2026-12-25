using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed class SheetItem : System.ComponentModel.INotifyPropertyChanged
{
    public SheetItem(SheetResult sheet) => Sheet = sheet;
    public SheetResult Sheet { get; }
    public int Revision { get; private set; }
    public string Material => Sheet.Material;
    public double Thickness => Sheet.Thickness;
    public string SizeText => $"{Sheet.Width:0.##} × {Sheet.Height:0.##} mm";
    public string Text => $"Tấm {Sheet.Index} · {Material} · {Thickness:0.##} mm · {SizeText} · {Sheet.Placements.Count} chi tiết · {Sheet.Utilization:P1}";
    public override string ToString() => Text;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public void RefreshPreview()
    {
        Revision++;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Revision)));
    }
}

/// <summary>Một nhóm chi tiết cùng vật liệu và độ dày cho sidebar Nesting.</summary>
public sealed class PartMaterialGroup
{
    public PartMaterialGroup(string material, double thickness, IReadOnlyList<PartItem> parts)
    {
        Material = material;
        Thickness = thickness;
        Parts = parts;
    }

    public string Material { get; }
    public double Thickness { get; }
    public string Label => $"{Material} · {Thickness:0.###} mm";
    public IReadOnlyList<PartItem> Parts { get; }
    public int UniqueCount => Parts.Count;
    public int TotalQuantity => Parts.Sum(p => p.RemainingQuantity);
}

/// <summary>Toàn bộ logic của cửa sổ chính; lớp WPF chỉ binding và vẽ.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const string StaleResultExportMessage = "Dữ liệu chi tiết của bản xếp đã thay đổi. Hãy chạy nesting lại trước khi xuất.";

    private sealed class ViewModelProgress<T> : IProgress<T>
    {
        private readonly SynchronizationContext? _context = SynchronizationContext.Current;
        private readonly Action<T> _report;

        public ViewModelProgress(Action<T> report) => _report = report;

        public void Report(T value)
        {
            if (_context == null)
            {
                _report(value);
                return;
            }
            _context.Post(static state =>
            {
                var (progress, item) = ((ViewModelProgress<T>, T))state!;
                progress._report(item);
            }, (this, value));
        }
    }

    private readonly IDialogService _dialogs;
    private readonly ProjectService _projectService = new();
    private readonly ProjectLifecycleService _projectLifecycleService = new();
    private readonly NestingOrchestrator _nestingOrchestrator = new();
    private readonly ManualPlacementService _manualPlacementService = new();
    private readonly Dictionary<SheetResult, Dictionary<int, string>> _manualPlacementErrors = new();
    private readonly Dictionary<string, int> _projectGroupPatternCounts = new(StringComparer.Ordinal);
    private readonly PartManagementService _partManagementService = new();
    private readonly SceneBuilder _sceneBuilder = new();
    private readonly ExportCoordinator _exportCoordinator = new();
    private readonly object _progressSync = new();
    private CancellationTokenSource? _cts;

    private PartItem? _selectedPart;
    private NestResult? _result;
    private SheetDefinition? _resultSheet;
    private SheetItem? _selectedSheet;
    private PreviewScene _scene;
    private int _selectedPlacement = -1;
    private readonly HashSet<int> _selectedPlacementIndices = new();
    private bool _syncingPlacementSelection;
    private bool _isBusy;
    private bool _isStale;
    private bool _isEdited;
    private readonly HashSet<PartItem> _observedParts = new();
    private bool _isProjectDirty;
    private string _status = "Sẵn sàng. Kéo file DXF/DWG vào cửa sổ hoặc bấm Thêm DXF/DWG.";
    private string _progress = "";
    private double _progressPercent;
    private string _summary = "";
    private string? _projectPath;
    private TimeSpan _lastNestDuration;
    private TimeSpan _elapsedNestTime;
    private TimeSpan? _estimatedRemainingTime;
    private DateTime? _lastNestAt;
    private SheetPreset? _preset;
    private string _selectedInfo = "";
    private ProjectGroupItem? _selectedProjectGroup;
    private ProjectGroupItem? _activeProjectGroup;
    private string _newProjectGroupName = "";
    private bool _syncingProjectGroups;
    private NestingSheetGroup? _selectedSheetGroup;
    private NestingPatternItem? _selectedNestingPattern;
    private readonly ProjectHistory _projectHistory;

    public MainViewModel(IDialogService dialogs, NestSettings? settings = null, ProjectHistory? projectHistory = null)
    {
        _dialogs = dialogs;
        _projectHistory = projectHistory ?? new ProjectHistory();
        Settings = settings ?? new NestSettings();
        _preset = Settings.SheetPresets.FirstOrDefault(p => Math.Abs(p.Width - Settings.SheetWidth) < 1e-6 && Math.Abs(p.Height - Settings.SheetHeight) < 1e-6);
        _scene = PreviewScene.Empty(Settings.ToSheet());
        var initialGroup = new ProjectGroupItem(Guid.NewGuid().ToString("N"), "Nhóm vật liệu 1", "");
        ProjectGroups.Add(initialGroup);
        _activeProjectGroup = initialGroup;
        _selectedProjectGroup = initialGroup;
        Settings.Changed += () =>
        {
            IsProjectDirty = true;
            if (_result == null) RebuildScene();
        };
        Settings.SheetPresets.CollectionChanged += (_, _) => IsProjectDirty = true;
        Parts.CollectionChanged += OnPartsChanged;
        ProjectGroups.CollectionChanged += (_, _) => NotifyProjectSummary();
        Cam.Changed += () => IsProjectDirty = true;

        AddDxfCommand = new AsyncRelayCommand(AddDxfDialog, () => !IsBusy, ex => Fail(ex.Message));
        AddFolderCommand = new AsyncRelayCommand(AddFolderDialog, () => !IsBusy, ex => Fail(ex.Message));
        AddRectCommand = new RelayCommand(AddRect, () => !IsBusy);
        RemoveCommand = new RelayCommand(RemoveSelected, () => !IsBusy && SelectedPart != null);
        ClearCommand = new RelayCommand(ClearParts, () => !IsBusy && Parts.Count > 0);
        RunCommand = new AsyncRelayCommand(RunAsync, () => Parts.Count > 0, ex => Fail("Lỗi khi nesting: " + ex.Message));
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        ExportDxfCommand = new RelayCommand(ExportDxf, () => !IsBusy && Result != null);
        RotateSelectedCommand = new RelayCommand(RotateSelected, () => !IsBusy && SelectedPlacement >= 0);
        DeletePlacementCommand = new RelayCommand(() => DeleteSelectedPlacements(), () => !IsBusy && _selectedPlacementIndices.Count > 0);
        DeleteSelectedSheetCommand = new RelayCommand(() => DeleteSelectedSheet(), () => !IsBusy && SelectedSheet != null);
        ClearNestingCommand = new RelayCommand(ClearNesting, () => !IsBusy && Result != null);
        AddManualSheetCommand = new RelayCommand(AddManualSheetFromDialog, () => !IsBusy);
        NewProjectCommand = new RelayCommand(() => CreateNewProjectFromDialog(), () => !IsBusy);
        OpenProjectCommand = new RelayCommand(() => OpenProjectDialog(), () => !IsBusy);
        OpenRecentProjectCommand = new RelayCommand(OpenRecentProject, parameter => IsIdle && parameter is RecentProject);
        SaveProjectCommand = new RelayCommand(() => SaveProject(false), () => !IsBusy);
        SaveProjectAsCommand = new RelayCommand(() => SaveProject(true), () => !IsBusy);
        CreateProjectGroupCommand = new RelayCommand(() => CreateProjectGroup(NewProjectGroupName), () => !IsBusy);
        RenameProjectGroupCommand = new RelayCommand(() => RenameProjectGroup(SelectedProjectGroup, NewProjectGroupName),
            () => !IsBusy && SelectedProjectGroup != null);
        DuplicateProjectGroupCommand = new RelayCommand(() => DuplicateProjectGroup(), () => !IsBusy && SelectedProjectGroup != null);
        RemoveProjectGroupCommand = new RelayCommand(() => RemoveProjectGroup(SelectedProjectGroup),
            () => !IsBusy && SelectedProjectGroup != null && ProjectGroups.Count > 1);
        ResetViewCommand = new RelayCommand(() => ResetViewRequested?.Invoke());
    }

    // ---------- trạng thái ----------

    public NestSettings Settings { get; }
    private sealed class PartCollection : ObservableCollection<PartItem>
    {
        public void AppendBatch(IReadOnlyList<PartItem> items)
        {
            if (items.Count == 0) return;
            CheckReentrancy();
            foreach (var item in items) Items.Add(item);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(NotifyCollectionChangedAction.Reset));
        }
    }

    private readonly PartCollection _parts = new();
    public ObservableCollection<PartItem> Parts => _parts;
    public ObservableCollection<SheetItem> Sheets { get; } = new();
    public ObservableCollection<NestingSheetGroup> SheetGroups { get; } = new();
    public CamWorkspace Cam { get; } = new();

    public CamEditor? OpenCam()
    {
        string? problem = IsStale ? "Bản xếp đã cũ. Hãy cập nhật Nesting trước khi chỉnh đường cắt." : null;
        if (SelectedNestingPattern is { } pattern && pattern.Sheets.Any(item =>
            _manualPlacementErrors.TryGetValue(item.Sheet, out var errors) && errors.Count > 0))
            problem = "Mẫu có vị trí không hợp lệ. Hãy sửa các chi tiết được đánh dấu trong Nesting.";
        return Cam.Open(SelectedNestingPattern, DefinitionFor, problem);
    }

    public IReadOnlyList<string> CheckCamPattern()
    {
        if (SelectedNestingPattern is not { } pattern) return ["Hãy chọn mẫu trong Nesting."];
        if (pattern.Sheet.Placements.Count == 0) return ["Mẫu đang chọn chưa có chi tiết."];
        var names = pattern.Sheet.Placements.Select(p => p.PartName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (GetChangedDxfSourceReason(Parts.Where(p => names.Contains(p.Name))) is { } reason) return [reason];
        var result = new NestResult();
        result.Sheets.Add(pattern.Sheet);
        return ValidateResultForExport(result);
    }

    public ObservableCollection<ProjectGroupItem> ProjectGroups { get; } = new();
    public ObservableCollection<string> Messages { get; } = new();
    /// <summary>Thông báo nhanh góc phải dưới cửa sổ.</summary>
    public ToastService Toasts { get; } = new();
    public ObservableCollection<SheetPreset> Presets => Settings.SheetPresets;
    public IReadOnlyList<PartMaterialGroup> PartGroups => Parts
        .Where(p => p.RemainingQuantity > 0)
        .GroupBy(p => (Material: MaterialKey(p.Material), p.Thickness))
        .OrderBy(g => g.First().Material, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.Key.Thickness)
        .Select(g => new PartMaterialGroup(
            string.IsNullOrWhiteSpace(g.First().Material) ? "Chưa khai báo vật liệu" : g.First().Material,
            g.Key.Thickness,
            g.ToList()))
        .ToList();
    public int RequiredCount => Parts.Sum(p => Math.Max(0, p.Quantity));
    public int PlacedCount => Result?.Sheets.Sum(s => s.Placements.Count) ?? 0;
    public int RemainingCount => Math.Max(0, RequiredCount - PlacedCount);
    public int ProjectGroupCount => ProjectGroups.Count;
    public int ProjectPartCount => ProjectGroups.Sum(group => group.PartCount);
    private IEnumerable<GroupMetrics> GroupStatistics => ProjectGroups.Select(g => g.Metrics).OfType<GroupMetrics>();
    public string ProjectUsage => GroupStatistics.Sum(g => g.StockArea) is > 0 and var area
        ? (GroupStatistics.Sum(g => g.UsedArea) / area).ToString("P1") : "—";
    public string ProjectQuantities => $"{GroupStatistics.Sum(g => g.Placed)} / {GroupStatistics.Sum(g => g.Requested)}";
    public long ProjectRemaining => GroupStatistics.Sum(g => Math.Max(0, g.Requested - g.Placed));
    public int ProjectPatterns => GroupStatistics.Sum(g => g.Patterns);
    public string ProjectLastTime => GroupStatistics.Where(g => g.LastAt != null).MaxBy(g => g.LastAt) is { } last
        ? $"{last.LastSeconds:0.#} giây" : "—";
    public string ProjectTotalTime => $"{GroupStatistics.Sum(g => g.TotalSeconds):0.#} giây";
    private double _workspaceNestSeconds;
    public int ProjectSheetCount => ProjectGroups.Sum(group => group.SheetCount);

    /// <summary>View lắng nghe để đưa khung nhìn về vừa khít tấm.</summary>
    public event Action? ResetViewRequested;

    public PartItem? SelectedPart
    {
        get => _selectedPart;
        set { if (Set(ref _selectedPart, value)) RaiseCommands(); }
    }

    public SheetPreset? SelectedPreset
    {
        get => _preset;
        set
        {
            if (Set(ref _preset, value) && value != null) Settings.ApplyPreset(value);
        }
    }

    public void AddSheetPreset(SheetPreset preset)
    {
        if (Settings.SheetPresets.Any(p => SamePresetProfile(p, preset)))
        {
            _dialogs.ShowMessage("Khổ tấm có cùng vật liệu, độ dày và kích thước đã tồn tại.");
            return;
        }
        Settings.SheetPresets.Add(preset);
        SelectedPreset = preset;
        LinkMatchingParts(preset);
        OnPropertyChanged(nameof(Presets));
    }

    public void EditSheetPreset(SheetPreset oldPreset, SheetPreset newPreset)
    {
        int index = Settings.SheetPresets.IndexOf(oldPreset);
        if (index < 0) return;
        if (Settings.SheetPresets.Where((_, i) => i != index).Any(p => SamePresetProfile(p, newPreset)))
        {
            _dialogs.ShowMessage("Khổ tấm có cùng vật liệu, độ dày và kích thước đã tồn tại.");
            return;
        }
        bool wasSelected = Equals(SelectedPreset, oldPreset);
        var linked = Parts.Where(p => Equals(p.AssignedPreset, oldPreset)).ToArray();
        Settings.SheetPresets[index] = newPreset;
        foreach (var part in linked)
        {
            if (part.PlacedQuantity == 0) part.AssignPreset(newPreset);
            else part.RelinkPreset(MatchesPartProfile(part, newPreset)
                ? newPreset : Presets.FirstOrDefault(preset => MatchesPartProfile(part, preset)));
        }
        LinkMatchingParts(newPreset);
        if (wasSelected) SelectedPreset = newPreset;
    }

    public void DeleteSheetPreset(SheetPreset preset)
    {
        bool wasSelected = Equals(SelectedPreset, preset);
        var linked = Parts.Where(p => Equals(p.AssignedPreset, preset)).ToArray();
        if (!Settings.SheetPresets.Remove(preset)) return;
        foreach (var part in linked)
            part.RelinkPreset(Presets.FirstOrDefault(other => MatchesPartProfile(part, other)));
        if (wasSelected) SelectedPreset = Settings.SheetPresets.FirstOrDefault();
        OnPropertyChanged(nameof(Presets));
    }

    public void UseSheetPreset(SheetPreset preset) => SelectedPreset = preset;

    private static bool SamePresetProfile(SheetPreset a, SheetPreset b) =>
        MaterialKey(a.Material) == MaterialKey(b.Material) &&
        Math.Round(a.Thickness, 4) == Math.Round(b.Thickness, 4) &&
        Math.Round(a.Width, 3) == Math.Round(b.Width, 3) &&
        Math.Round(a.Height, 3) == Math.Round(b.Height, 3);

    private static bool MatchesPartProfile(PartItem part, SheetPreset preset) =>
        MaterialKey(part.Material) == MaterialKey(preset.Material) &&
        Math.Round(part.Thickness, 4) == Math.Round(preset.Thickness, 4);

    private void LinkMatchingParts(SheetPreset preset)
    {
        foreach (var part in Parts.Where(p => p.AssignedPreset == null && MatchesPartProfile(p, preset)))
            part.RelinkPreset(preset);
    }

    private void LinkAllMatchingParts() => _projectLifecycleService.LinkAllMatchingParts(Parts, Settings.SheetPresets);

    public int AssignPresetToParts(IEnumerable<PartItem> parts, SheetPreset preset)
    {
        int count = 0;
        foreach (var part in parts.Distinct())
        {
            part.AssignPreset(preset);
            count++;
        }
        if (count > 0) Status = $"Đã gán {preset.Material} · {preset.Thickness:0.###} mm cho {count} chi tiết.";
        return count;
    }

    public void AssignPresetToPart(PartItem part, SheetPreset preset) => part.AssignPreset(preset);

    public NestResult? Result
    {
        get => _result;
        private set
        {
            if (!Set(ref _result, value)) return;
            OnPropertyChanged(nameof(PlacedCount));
            OnPropertyChanged(nameof(RemainingCount));
            UpdateRemainingQuantities();
            OnPropertyChanged(nameof(PartGroups));
            UpdateActiveGroupSummary();
            RaiseCommands();
        }
    }

    public SheetItem? SelectedSheet
    {
        get => _selectedSheet;
        set
        {
            if (Set(ref _selectedSheet, value))
            {
                var group = SheetGroups.FirstOrDefault(candidate => candidate.Sheets.Contains(value));
                if (!ReferenceEquals(_selectedSheetGroup, group))
                {
                    _selectedSheetGroup = group;
                    OnPropertyChanged(nameof(SelectedSheetGroup));
                    OnPropertyChanged(nameof(SelectedSheetGroupCount));
                    OnPropertyChanged(nameof(SelectedSheetGroupPhysicalCount));
                }
                SetSelectedPatternForSheet(value, group);
                OnPropertyChanged(nameof(SelectedSheetGroupPosition));
                _selectedPlacementIndices.Clear();
                OnPropertyChanged(nameof(SelectedPlacementIndices));
                SelectedPlacement = -1;
                RebuildScene();
                ResetViewRequested?.Invoke();
                RaiseCommands();
            }
        }
    }

    public NestingSheetGroup? SelectedSheetGroup
    {
        get => _selectedSheetGroup;
        set
        {
            if (!Set(ref _selectedSheetGroup, value)) return;
            OnPropertyChanged(nameof(SelectedSheetGroupCount));
            OnPropertyChanged(nameof(SelectedSheetGroupPhysicalCount));
            OnPropertyChanged(nameof(SelectedSheetGroupPosition));
            if (value != null && !value.Sheets.Contains(SelectedSheet))
                SelectedNestingPattern = value.Patterns.FirstOrDefault();
        }
    }

    public NestingPatternItem? SelectedNestingPattern
    {
        get => _selectedNestingPattern;
        set
        {
            if (ReferenceEquals(_selectedNestingPattern, value)) return;
            _selectedNestingPattern = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedSheetGroupPosition));
            if (value != null && !ReferenceEquals(SelectedSheet, value.Representative))
                SelectedSheet = value.Representative;
        }
    }

    public int SelectedSheetGroupCount => SelectedSheetGroup?.PatternCount ?? 0;
    public int SelectedSheetGroupPhysicalCount => SelectedSheetGroup?.Sheets.Count ?? 0;
    public int SelectedSheetGroupPosition => SelectedSheetGroup == null || SelectedSheet == null
        ? 0
        : SelectedSheetGroup.Patterns.ToList().FindIndex(pattern => pattern.Sheets.Contains(SelectedSheet)) + 1;

    private void SetSelectedPatternForSheet(SheetItem? sheet, NestingSheetGroup? group)
    {
        var pattern = sheet == null ? null : group?.Patterns.FirstOrDefault(candidate => candidate.Sheets.Contains(sheet));
        if (ReferenceEquals(_selectedNestingPattern, pattern)) return;
        _selectedNestingPattern = pattern;
        OnPropertyChanged(nameof(SelectedNestingPattern));
    }

    public PreviewScene Scene { get => _scene; private set => Set(ref _scene, value); }

    public int SelectedPlacement
    {
        get => _selectedPlacement;
        set
        {
            if (!Set(ref _selectedPlacement, value)) return;
            if (!_syncingPlacementSelection)
            {
                _selectedPlacementIndices.Clear();
                if (value >= 0) _selectedPlacementIndices.Add(value);
            }
            SelectedInfo = DescribeSelected();
            RaiseCommands();
        }
    }

    public IReadOnlyCollection<int> SelectedPlacementIndices => _selectedPlacementIndices;

    public void RefreshPlacementSelection()
    {
        int count = CurrentSheet?.Placements.Count ?? 0;
        SetSelectedPlacements(_selectedPlacementIndices.Where(i => i < count), SelectedPlacement);
    }

    public void SetSelectedPlacements(IEnumerable<int> indices, int primaryIndex = -1)
    {
        int count = CurrentSheet?.Placements.Count ?? 0;
        var valid = indices.Where(i => i >= 0 && i < count).Distinct().ToHashSet();
        if (primaryIndex < 0 || !valid.Contains(primaryIndex)) primaryIndex = valid.Order().FirstOrDefault(-1);
        _selectedPlacementIndices.Clear();
        foreach (int index in valid) _selectedPlacementIndices.Add(index);
        _syncingPlacementSelection = true;
        SelectedPlacement = primaryIndex;
        _syncingPlacementSelection = false;
        OnPropertyChanged(nameof(SelectedPlacementIndices));
        RaiseCommands();
    }

    public string SelectedInfo { get => _selectedInfo; private set => Set(ref _selectedInfo, value); }
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) { OnPropertyChanged(nameof(IsIdle)); RaiseCommands(); } } }
    public bool IsIdle => !IsBusy;
    public bool IsStale { get => _isStale; private set => Set(ref _isStale, value); }
    public bool IsEdited { get => _isEdited; private set => Set(ref _isEdited, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public string Progress { get => _progress; private set => Set(ref _progress, value); }
    public double ProgressPercent { get => _progressPercent; private set => Set(ref _progressPercent, value); }
    public string ElapsedNestTimeText => FormatProgressTime(_elapsedNestTime);
    public string EstimatedRemainingTimeText => _estimatedRemainingTime is { } time
        ? FormatProgressTime(time)
        : "Đang ước tính...";
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public TimeSpan LastNestDuration { get => _lastNestDuration; private set => Set(ref _lastNestDuration, value); }
    public DateTime? LastNestAt { get => _lastNestAt; private set => Set(ref _lastNestAt, value); }

    private static string FormatProgressTime(TimeSpan time) =>
        time.TotalMinutes >= 1
            ? $"{(int)time.TotalMinutes:00}:{time.Seconds:00}"
            : $"{time.TotalSeconds:0} giây";

    private void UpdateProgressClock(Stopwatch stopwatch)
    {
        lock (_progressSync)
        {
            _elapsedNestTime = stopwatch.Elapsed;
            OnPropertyChanged(nameof(ElapsedNestTimeText));
            UpdateEstimatedRemainingTime();
        }
    }

    private void UpdateEstimatedRemainingTime()
    {
        if (ProgressPercent <= 0)
        {
            _estimatedRemainingTime = null;
        }
        else
        {
            double remainingSeconds = _elapsedNestTime.TotalSeconds * (100 - ProgressPercent) / ProgressPercent;
            _estimatedRemainingTime = TimeSpan.FromSeconds(Math.Max(0, remainingSeconds));
        }
        OnPropertyChanged(nameof(EstimatedRemainingTimeText));
    }

    private void UpdateProgressEstimate(double completed, double inFlight, long total)
    {
        if (total <= 0) return;
        lock (_progressSync)
        {
            double estimate = Math.Clamp((completed + inFlight) / total * 100, 0, 99);
            if (estimate > ProgressPercent)
            {
                ProgressPercent = estimate;
                UpdateEstimatedRemainingTime();
            }
        }
    }

    private async Task RefreshProgressClockAsync(Stopwatch stopwatch)
    {
        while (stopwatch.IsRunning)
        {
            UpdateProgressClock(stopwatch);
            await Task.Delay(500);
        }
        UpdateProgressClock(stopwatch);
    }
    public string? ProjectPath
    {
        get => _projectPath;
        private set
        {
            if (!Set(ref _projectPath, value)) return;
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(ProjectName));
            OnPropertyChanged(nameof(ProjectSaveState));
        }
    }
    public bool IsProjectDirty
    {
        get => _isProjectDirty;
        private set
        {
            if (Set(ref _isProjectDirty, value))
                OnPropertyChanged(nameof(ProjectSaveState));
        }
    }
    public string ProjectSaveState => IsProjectDirty ? "Chưa lưu thay đổi" : ProjectPath == null ? "Chưa có file lưu" : "Đã lưu";
    public string NewProjectGroupName { get => _newProjectGroupName; set => Set(ref _newProjectGroupName, value); }
    public ProjectGroupItem? SelectedProjectGroup
    {
        get => _selectedProjectGroup;
        set
        {
            if (!Set(ref _selectedProjectGroup, value) || _syncingProjectGroups) return;
            if (value == null)
            {
                RestoreSelectedProjectGroup(_activeProjectGroup);
                return;
            }
            OnPropertyChanged(nameof(Title));
            ActivateProjectGroup(value);
            RaiseCommands();
        }
    }
    public string Title => ProjectPath == null ? "Dự án mới" : Path.GetFileNameWithoutExtension(ProjectPath);
    public string ProjectName => ProjectPath == null ? "Dự án mới" : Path.GetFileNameWithoutExtension(ProjectPath);
    public SheetDefinition? ResultSheet => _resultSheet;

    // ---------- lệnh ----------

    public AsyncRelayCommand AddDxfCommand { get; }
    public AsyncRelayCommand AddFolderCommand { get; }
    public RelayCommand AddRectCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand ClearCommand { get; }
    public AsyncRelayCommand RunCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportDxfCommand { get; }
    public RelayCommand RotateSelectedCommand { get; }
    public RelayCommand DeletePlacementCommand { get; }
    public RelayCommand DeleteSelectedSheetCommand { get; }
    public RelayCommand ClearNestingCommand { get; }
    public RelayCommand AddManualSheetCommand { get; }
    public RelayCommand NewProjectCommand { get; }
    public RelayCommand OpenProjectCommand { get; }
    public void RemoveRecentProject(RecentProject? project)
    {
        if (project == null && !_dialogs.ConfirmDestructive("Xóa lịch sử dự án",
                "Xóa toàn bộ lịch sử dự án gần đây trên máy này?", "Xóa")) return;
        try { _projectHistory.Remove(project); }
        catch (Exception ex) { Fail("Không lưu được lịch sử dự án: " + ex.Message); }
    }

    public RelayCommand OpenRecentProjectCommand { get; }
    public ReadOnlyObservableCollection<RecentProject> RecentProjects => _projectHistory.Projects;
    public RelayCommand SaveProjectCommand { get; }
    public RelayCommand SaveProjectAsCommand { get; }
    public RelayCommand CreateProjectGroupCommand { get; }
    public RelayCommand RenameProjectGroupCommand { get; }
    public RelayCommand DuplicateProjectGroupCommand { get; }
    public RelayCommand RemoveProjectGroupCommand { get; }
    public RelayCommand ResetViewCommand { get; }

    private void RaiseCommands()
    {
        AddDxfCommand.RaiseCanExecuteChanged();
        AddFolderCommand.RaiseCanExecuteChanged();
        AddRectCommand.RaiseCanExecuteChanged();
        RemoveCommand.RaiseCanExecuteChanged();
        ClearCommand.RaiseCanExecuteChanged();
        RunCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        ExportDxfCommand.RaiseCanExecuteChanged();
        RotateSelectedCommand.RaiseCanExecuteChanged();
        DeletePlacementCommand.RaiseCanExecuteChanged();
        DeleteSelectedSheetCommand.RaiseCanExecuteChanged();
        ClearNestingCommand.RaiseCanExecuteChanged();
        AddManualSheetCommand.RaiseCanExecuteChanged();
        NewProjectCommand.RaiseCanExecuteChanged();
        OpenProjectCommand.RaiseCanExecuteChanged();
        OpenRecentProjectCommand.RaiseCanExecuteChanged();
        SaveProjectCommand.RaiseCanExecuteChanged();
        SaveProjectAsCommand.RaiseCanExecuteChanged();
        CreateProjectGroupCommand.RaiseCanExecuteChanged();
        RenameProjectGroupCommand.RaiseCanExecuteChanged();
        DuplicateProjectGroupCommand.RaiseCanExecuteChanged();
        RemoveProjectGroupCommand.RaiseCanExecuteChanged();
    }

    // ---------- chi tiết ----------

    private void OnPartsChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        ResetNestingHistory();
        IsProjectDirty = true;
        if (e.Action == NotifyCollectionChangedAction.Reset)
            foreach (var part in _observedParts.Except(Parts).ToArray()) DetachPart(part);
        if (e.OldItems != null)
            foreach (PartItem part in e.OldItems) DetachPart(part);
        var added = e.Action == NotifyCollectionChangedAction.Reset ? Parts.AsEnumerable() : e.NewItems?.Cast<PartItem>();
        if (added != null)
            foreach (PartItem part in added)
            {
                if (!_observedParts.Add(part)) continue;
                part.Changed += OnPartChanged;
                part.QuantityChanged += OnPartChanged;
                part.PriorityChanged += OnPriorityChanged;
                part.BeforePlacementChange = item => TryPreparePartChanges(new[] { item });
                part.WarnInvalidQuantity = _dialogs.ShowWarning;
                part.ResolveName = name => UniqueName(name, part);
            }
        int start = e.Action == NotifyCollectionChangedAction.Add ? Math.Max(0, e.NewStartingIndex) : 0;
        for (int i = start; i < Parts.Count; i++) Parts[i].SetSequence(i + 1);
        NotifyPartSummaries();
        UpdateActiveGroupSummary();
        if (_result != null && e.Action != NotifyCollectionChangedAction.Add)
        {
            var remainingNames = Parts.Select(part => part.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (_result.Sheets.Any(sheet => sheet.Placements.Any(placement => !remainingNames.Contains(placement.PartName))))
                MarkStale();
        }
        RaiseCommands();
    }

    private void DetachPart(PartItem part)
    {
        if (!_observedParts.Remove(part)) return;
        part.Changed -= OnPartChanged;
        part.QuantityChanged -= OnPartChanged;
        part.PriorityChanged -= OnPriorityChanged;
        part.BeforePlacementChange = null;
        part.WarnInvalidQuantity = null;
        part.ResolveName = null;
    }

    private void OnPriorityChanged() => IsProjectDirty = true;

    private void OnPartChanged(PartItem _)
    {
        ResetNestingHistory();
        IsProjectDirty = true;
        NotifyPartSummaries();
        UpdateActiveGroupSummary();
        if (Result != null)
        {
            UpdateUnplacedFromRemaining();
            if (_resultSheet != null) Summary = ReportBuilder.Summary(Result, _resultSheet);
        }
    }

    public bool TryPreparePartChanges(IEnumerable<PartItem> parts, Func<string, bool>? confirm = null)
    {
        if (!IsIdle) return false;
        return PreparePartChanges(parts, confirm);
    }

    private bool PreparePartChanges(IEnumerable<PartItem> parts, Func<string, bool>? confirm = null)
    {
        var affected = FindPartPlacements(parts);
        if (affected.Length == 0) return true;
        int count = affected.Sum(item => item.Indices.Length);
        string details = DescribeAffectedSheets(affected);
        string message = $"Đổi thuộc tính sẽ ảnh hưởng đến các bản xếp hiện có. Gỡ {count} bản khỏi {affected.Length} tấm rồi áp dụng?\n\n{details}\n\nVị trí các chi tiết khác được giữ nguyên.";
        if (!(confirm?.Invoke(message) ?? _dialogs.ConfirmDestructive("Đổi thuộc tính chi tiết", message, "Gỡ bản xếp và áp dụng")))
            return false;

        RemovePartPlacements(affected);
        RefreshAfterPartRemoval();
        return true;
    }

    private sealed record PartPlacementRemoval(SheetResult Sheet, int[] Indices);

    private PartPlacementRemoval[] FindPartPlacements(IEnumerable<PartItem> parts)
    {
        if (Result == null) return Array.Empty<PartPlacementRemoval>();
        var names = parts.Where(Parts.Contains).Select(part => part.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Result.Sheets.Select(sheet =>
            new PartPlacementRemoval(sheet, Enumerable.Range(0, sheet.Placements.Count)
                .Where(index => names.Contains(sheet.Placements[index].PartName)).OrderDescending().ToArray()))
            .Where(item => item.Indices.Length > 0).ToArray();
    }

    private string DescribeAffectedSheets(IEnumerable<PartPlacementRemoval> affected)
    {
        var names = SheetGroups.SelectMany(group => group.Patterns)
            .SelectMany(pattern => pattern.Sheets.Select(item => (item.Sheet, pattern.Name)))
            .ToDictionary(item => item.Sheet, item => item.Name);
        return string.Join("\n", affected.Select(item =>
            $"• {names.GetValueOrDefault(item.Sheet, $"Tấm {item.Sheet.Index}")} · tấm #{item.Sheet.Index}: {item.Indices.Length} bản"));
    }

    private void RemovePartPlacements(PartPlacementRemoval[] affected)
    {
        if (affected.Length == 0) return;
        foreach (var (sheet, indices) in affected)
        {
            foreach (int index in indices) sheet.Placements.RemoveAt(index);
            RemovePlacementErrors(sheet, indices);
            sheet.IsModified = true;
        }
        IsEdited = true;
        IsProjectDirty = true;
    }

    private void RefreshAfterPartRemoval()
    {
        UpdateUnplacedFromRemaining();
        NotifyPartSummaries();
        OnPropertyChanged(nameof(PlacedCount));
        RefreshSheetItems();
        SetSelectedPlacements(Array.Empty<int>());
        RebuildScene();
        if (Result != null && _resultSheet != null) Summary = ReportBuilder.Summary(Result, _resultSheet);
        UpdateActiveGroupSummary();
    }

    private void NotifyPartSummaries()
    {
        UpdateRemainingQuantities();
        OnPropertyChanged(nameof(PartGroups));
        OnPropertyChanged(nameof(RequiredCount));
        OnPropertyChanged(nameof(RemainingCount));
    }

    private void UpdateRemainingQuantities()
    {
        var placedByName = Result?.Sheets.SelectMany(s => s.Placements)
            .GroupBy(p => p.PartName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in Parts)
            part.SetPlacedQuantity(placedByName.GetValueOrDefault(part.Name));
    }

    private void MarkStale()
    {
        if (!IsStale) { IsStale = true; Status = "Bản xếp chứa chi tiết không còn trong danh sách. Hãy cập nhật bản xếp."; }
    }

    public async Task AddDxfDialog()
    {
        var files = _dialogs.PickOpenFiles("Chọn bản vẽ DXF/DWG", PartManagementService.DrawingFilter);
        if (files.Length > 0) await AddPathsAsync(files);
    }

    public async Task AddFolderDialog()
    {
        var f = _dialogs.PickFolder("Chọn thư mục chứa các file DXF/DWG");
        if (f != null) await AddPathsAsync(new[] { f });
    }

    /// <summary>Thêm file/thư mục (kéo thả hoặc hộp thoại). File không phải DXF/DWG bị bỏ qua. Trả về số chi tiết đã thêm.</summary>
    public int AddPaths(IEnumerable<string> paths) => AddPathsCore(paths, background: false).GetAwaiter().GetResult();

    public Task<int> AddPathsAsync(IEnumerable<string> paths) => AddPathsCore(paths, background: true);

    private string? _fileActivity;
    public string? FileActivity
    {
        get => _fileActivity;
        private set
        {
            if (Set(ref _fileActivity, value))
            {
                OnPropertyChanged(nameof(IsFileActivity));
                OnPropertyChanged(nameof(ShowNestProgress));
            }
        }
    }
    public bool IsFileActivity => FileActivity != null;
    public bool ShowNestProgress => !IsFileActivity;
    public bool IsImportingFiles { get; private set; }

    public async Task<DxfRescanResult> RescanProjectDxfAsync()
    {
        if (!IsIdle) return new DxfRescanResult(0, 0, 0, 0, []);
        var activeRows = Parts.Where(part => part.IsDxf)
            .Select(part => new DxfRescanService.SourceRow(part.Name, Path.GetFullPath(part.SourcePath), part.PendingSourceHash ?? part.SourceHash,
                part.Layers.ToDictionary(layer => layer.Name, layer => layer.Mode, StringComparer.OrdinalIgnoreCase),
                ActivePart: part)).ToArray();
        var otherGroups = ProjectGroups.Where(group => group != _activeProjectGroup && !string.IsNullOrWhiteSpace(group.Path))
            .Select(group => (Group: group, group.Name, group.Path)).ToArray();
        var progress = new Progress<string>(message => { if (IsImportingFiles) FileActivity = message; });
        IsImportingFiles = true;
        FileActivity = "Đang quét lại nguồn";
        IsBusy = true;
        try
        {
            var scan = await Task.Run(() => DxfRescanService.Prepare(activeRows, otherGroups, progress));
            var active = scan.Updates.Where(update => update.Row.ActivePart != null).ToArray();
            int updated = 0, skipped = 0;
            if (PreparePartChanges(active.Select(update => update.Row.ActivePart!)))
            {
                foreach (var (row, prepared) in active)
                {
                    row.ActivePart!.ApplyDxfRescan(prepared);
                    updated++;
                }
            }
            else skipped += active.Length;

            var savedUpdates = scan.Updates.Where(update => update.Row.SavedPart != null).ToDictionary(update => update.Row);
            foreach (var group in scan.Groups)
            {
                var changes = group.Rows.Where(savedUpdates.ContainsKey).Select(row => savedUpdates[row]).ToArray();
                if (changes.Length == 0) continue;
                var names = changes.Select(change => change.Row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var affected = group.Workspace.Result?.Sheets
                    .Select(sheet => (sheet.Index, Count: sheet.Placements.Count(p => names.Contains(p.PartName))))
                    .Where(sheet => sheet.Count > 0).ToArray() ?? [];
                if (affected.Length > 0)
                {
                    string details = string.Join("\n", affected.Select(sheet => $"• Tấm #{sheet.Index}: {sheet.Count} bản"));
                    if (!_dialogs.ConfirmDestructive("Cập nhật bản vẽ đã thay đổi",
                            $"Bản vẽ trong nhóm {group.Group.Name} đã thay đổi. Gỡ các bản bị ảnh hưởng rồi cập nhật?\n\n{details}",
                            "Gỡ bản xếp và cập nhật"))
                    {
                        skipped += changes.Length;
                        continue;
                    }
                }
                try
                {
                    await Task.Run(() =>
                    {
                        DxfRescanService.ApplySavedRows(group.Workspace, changes);
                        ProjectStore.SaveRescannedWorkspace(group.Path, group.Workspace, group.Original);
                    });
                    updated += changes.Length;
                    if (affected.Length > 0 && group.Group.Metrics is { } metrics)
                        group.Group.Metrics = metrics with
                        {
                            Placed = group.Workspace.Result!.Sheets.Sum(sheet => (long)sheet.Placements.Count),
                            UsedArea = group.Workspace.Result.Sheets.Sum(sheet => sheet.Placements.Sum(part => part.Area))
                        };
                    IsProjectDirty = true;
                }
                catch (Exception ex) when (DxfRescanService.IsWorkspaceError(ex))
                {
                    scan.Problems.Add($"Nhóm {group.Group.Name}: {ex.Message}");
                }
            }
            PostMessages(scan.Problems);
            NotifyProjectSummary();
            Status = $"Đã kiểm tra {scan.Checked} file DXF/DWG · {scan.Unchanged} không đổi · {updated} dòng cập nhật.";
            return new DxfRescanResult(scan.Checked, scan.Unchanged, updated, skipped, scan.Problems);
        }
        finally { IsBusy = false; FileActivity = null; IsImportingFiles = false; }
    }

    private async Task<int> AddPathsCore(IEnumerable<string> paths, bool background)
    {
        if (!IsIdle) return 0;
        IsImportingFiles = true;
        FileActivity = "Đang đọc file DXF/DWG";
        IsBusy = true;
        try
        {
            var group = _activeProjectGroup;
            var path = ProjectPath;
            var inputs = paths.ToArray();
            var known = Parts.Where(p => p.IsDxf).Select(p => p.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var problems = new List<string>();
            IProgress<string>? progress = background && SynchronizationContext.Current != null
                ? new Progress<string>(message => { if (IsImportingFiles) FileActivity = message; }) : null;
            var items = background
                ? await Task.Run(() => ReadFiles(inputs, known, problems, progress))
                : ReadFiles(inputs, known, problems);
            if (group != _activeProjectGroup || path != ProjectPath) return 0;
            var names = Parts.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var dxfErrors = new List<string>();
            foreach (var item in items)
            {
                string original = item.Name;
                for (int suffix = 2; !names.Add(item.Name); suffix++)
                    item.Name = $"{original}_{suffix}";
                _partManagementService.AssignDxfPreset(item, Settings);
                if (item.Error is { } error)
                {
                    string issue = $"{item.Name}: {error}";
                    problems.Add(issue);
                    dxfErrors.Add(issue);
                }
                foreach (var warning in item.Warnings) problems.Add($"{item.Name}: {warning}");
            }
            if (items.Count > 0) _parts.AppendBatch(items);
            return ReportImport(items.Count, problems, dxfErrors);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Fail("Không thể nhập DXF/DWG: " + ex.Message);
            return 0;
        }
        finally { IsBusy = false; FileActivity = null; IsImportingFiles = false; }
    }

    private static List<PartItem> ReadFiles(string[] paths, HashSet<string> known, List<string> problems, IProgress<string>? progress = null)
    {
        var files = PartManagementService.DrawingFiles(paths).ToList();

        var items = new List<PartItem>();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < files.Count; i++)
        {
            if (i == 0 || i == files.Count - 1 || timer.ElapsedMilliseconds >= 100)
            {
                progress?.Report($"Đang đọc DXF/DWG · {i + 1}/{files.Count}");
                timer.Restart();
            }
            var f = files[i];
            var full = Path.GetFullPath(f);
            if (!known.Add(full))
            {
                problems.Add($"{Path.GetFileName(f)}: đã có trong danh sách.");
                continue;
            }
            try
            {
                items.Add(PartItem.ReadDxfForList(full));
            }
            catch (Exception ex) { problems.Add($"{Path.GetFileName(f)}: KHÔNG ĐỌC ĐƯỢC - {ex.Message}"); }
        }

        if (files.Count == 0) problems.Add("Không có file DXF/DWG nào trong mục đã chọn.");

        return items;
    }

    private int ReportImport(int added, List<string> problems, List<string> dxfErrors)
    {
        PostMessages(problems);
        Status = $"Đã thêm {added} chi tiết" + (problems.Count > 0 ? $", {problems.Count} thông báo (xem khung Thông báo)." : ".");
        if (problems.Count > 0) Toasts.Show(ToastKind.Warning, $"Thêm {added} chi tiết, {problems.Count} vấn đề", problems[0]);
        else if (added > 0) Toasts.Show(ToastKind.Success, $"Đã thêm {added} chi tiết");
        if (SelectedPart == null && Parts.Count > 0) SelectedPart = Parts[^1];
        if (dxfErrors.Count > 0)
        {
            const int previewCount = 8;
            string details = string.Join("\n• ", dxfErrors.Take(previewCount));
            string additional = dxfErrors.Count > previewCount ? $"\n\nCòn {dxfErrors.Count - previewCount} lỗi. Xem các dòng được đánh dấu trong danh sách chi tiết." : "";
            _dialogs.ShowMessage($"Quét DXF/DWG phát hiện {dxfErrors.Count} chi tiết lỗi.\n\n• {details}{additional}");
        }
        return added;
    }

    public async Task ImportCombinedDrawingAsync(CombinedDrawing drawing)
    {
        if (ProjectPath == null || !IsIdle) throw new InvalidOperationException("Hãy mở dự án trước khi nhập.");
        string path = ProjectPath;
        var settings = new NestSettings();
        settings.FromJson(Settings.ToJson());
        var items = await Task.Run(() => _partManagementService.ExtractDrawing(drawing, path, settings));
        AppendImportedDrawing(items);
    }

    public void ImportCombinedDrawing(CombinedDrawing drawing)
    {
        if (ProjectPath == null || !IsIdle) throw new InvalidOperationException("Hãy mở dự án trước khi nhập.");
        AppendImportedDrawing(_partManagementService.ExtractDrawing(drawing, ProjectPath, Settings));
    }

    private void AppendImportedDrawing(List<PartItem> items)
    {
        var names = Parts.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            string original = item.Name;
            for (int suffix = 2; !names.Add(item.Name); suffix++)
                item.Name = $"{original}_{suffix}";
        }
        _parts.AppendBatch(items);
        SelectedPart = items[0];
        Status = $"Đã nhập {items.Count} chi tiết từ bản vẽ tổng.";
        Toasts.Show(ToastKind.Success, Status);
    }

    public void AddRect()
    {
        var item = _partManagementService.AddRectangle(Parts, UniqueName);
        SelectedPart = item;
        Status = "Đã thêm hình chữ nhật 200 x 100: sửa Rộng/Cao/Số lượng ngay trong bảng.";
    }

    public PartItem AddTemplate(StandardPartShape shape, double width, double height, int sides = 6, double ratio = 0.5)
    {
        string prefix = shape switch
        {
            StandardPartShape.Circle => "Hinh_tron",
            StandardPartShape.Triangle => "Tam_giac",
            StandardPartShape.RightTriangle => "Tam_giac_vuong",
            StandardPartShape.Trapezoid => "Hinh_thang",
            StandardPartShape.Ring => "Vanh_khuyen",
            StandardPartShape.Polygon => $"Da_giac_{sides}_canh",
            _ => "Chu_nhat"
        };
        var item = PartItem.NewTemplate(UniqueName(prefix, null), shape, width, height, sides, ratio: ratio);
        Parts.Add(item);
        SelectedPart = item;
        Status = $"Đã thêm mẫu {item.KindText.ToLowerInvariant()} {item.Width:0.##} × {item.Height:0.##} mm.";
        return item;
    }

    public void RemoveSelected()
    {
        if (SelectedPart == null) return;
        int i = Parts.IndexOf(SelectedPart);
        if (RemoveParts(new[] { SelectedPart }) == 0) return;
        SelectedPart = Parts.Count == 0 ? null : Parts[Math.Min(i, Parts.Count - 1)];
    }

    public int RemoveParts(IEnumerable<PartItem> parts, Func<string, bool>? confirm = null)
    {
        if (!IsIdle) return 0;
        var selected = parts.Where(Parts.Contains).Distinct().ToArray();
        if (selected.Length == 0) return 0;
        var affected = FindPartPlacements(selected);
        string details = affected.Length == 0 ? "" : $"\n\nCác bản đã xếp sau đây cũng sẽ bị gỡ:\n{DescribeAffectedSheets(affected)}";
        string message = $"Xóa {selected.Length} dòng chi tiết?{details}";
        if (!(confirm?.Invoke(message) ?? _dialogs.ConfirmDestructive("Xóa chi tiết", message, "Xóa"))) return 0;
        RemovePartPlacements(affected);
        int removing = _partManagementService.RemoveParts(Parts, selected);
        if (SelectedPart != null && selected.Contains(SelectedPart)) SelectedPart = null;
        if (Result != null) RefreshAfterPartRemoval();
        Status = $"Đã xóa {removing} dòng Part.";
        return removing;
    }

    public void ClearParts()
    {
        RemoveParts(Parts.ToArray());
    }

    /// <summary>Tên chưa trùng (so không phân biệt hoa thường); except = dòng đang đổi tên.</summary>
    public string UniqueName(string name, PartItem? except) =>
        _partManagementService.UniqueName(Parts, name, except);

    private void PostMessages(IEnumerable<string> msgs)
    {
        foreach (var m in msgs) Messages.Add(m);
    }

    // ---------- nesting ----------

    public Task RunAsync() => RunPartsAsync(Parts.ToArray(), append: false);

    public Task RunSelectedAsync(IEnumerable<PartItem> selected, Func<bool>? configureRun = null)
    {
        var requested = selected.ToHashSet();
        return RunPartsAsync(Parts.Where(requested.Contains).ToArray(), append: true, configureRun);
    }

    private async Task RunPartsAsync(IReadOnlyList<PartItem> requested, bool append, Func<bool>? configureRun = null)
    {
        if (IsBusy) return;
        if (requested.Count == 0)
        {
            _dialogs.ShowMessage("Chọn ít nhất một dòng trong tab Chi tiết để nesting.");
            return;
        }
        var previous = append ? Result : null;
        var requestedParts = requested.ToHashSet();
        if (GetChangedDxfSourceReason(append
                ? Parts.Where(part => requestedParts.Contains(part) || part.PlacedQuantity > 0)
                : requested) is { } sourceError)
        {
            _dialogs.ShowMessage(sourceError);
            return;
        }
        if (previous != null && IsStale)
        {
            _dialogs.ShowMessage("Bố trí hiện tại đã cũ. Hãy xóa kết quả cũ trong tab Nesting, rồi chọn các chi tiết cần xếp và chạy lại.");
            return;
        }

        var quantities = requested.ToDictionary(part => part, part => append ? part.RemainingQuantity : part.Quantity);
        var pending = requested.Where(part => quantities[part] > 0).ToList();
        var skipped = pending.Where(p => !p.IsValid).ToList();
        var usable = pending.Where(p => p.IsValid).ToList();
        if (pending.Count == 0 && append)
        {
            _dialogs.ShowMessage("Các dòng đang chọn không còn số lượng cần xếp.");
            return;
        }
        if (usable.Count == 0 && !skipped.Any(p => p.HasDxfError))
        {
            _dialogs.ShowMessage("Không có chi tiết hợp lệ để nesting (cần kích thước lớn hơn 0 và số lượng lớn hơn 0).");
            return;
        }
        long totalInstances = usable.Sum(part => (long)quantities[part]);
        if (totalInstances > NestEngine.MaxPartInstances)
        {
            _dialogs.ShowMessage($"Tổng số chi tiết vượt giới hạn {NestEngine.MaxPartInstances:N0} cho mỗi lần nesting.");
            return;
        }

        if (configureRun != null && !configureRun()) return;
        var bad = Settings.Validate();
        if (bad != null) { _dialogs.ShowMessage(bad); return; }

        var validSheets = Settings.SheetPresets.Where(s => !string.IsNullOrWhiteSpace(s.Material) &&
            !string.Equals(s.Material, "Chưa phân loại", StringComparison.OrdinalIgnoreCase) && s.Thickness > 0 &&
            s.Width > 2 * Settings.Margin && s.Height > 2 * Settings.Margin).ToList();
        var preflight = _nestingOrchestrator.BuildPreflightIssues(pending, Settings, validSheets);
        var materialGroups = _nestingOrchestrator.GroupMaterialThicknesses(usable).ToList();
        if (preflight.Count > 0)
        {
            Messages.Clear();
            foreach (var message in preflight) Messages.Add(message);
            Status = $"Chưa thể nesting: kiểm tra chi tiết và khổ tấm ({preflight.Count} vấn đề).";
            _dialogs.ShowMessage("Kiểm tra trước khi nesting:\n\n• " + string.Join("\n• ", preflight));
            return;
        }

        if (configureRun == null && !_dialogs.Confirm($"Bắt đầu nesting {totalInstances:N0} chi tiết cho {materialGroups.Count} nhóm vật liệu?"))
            return;

        // Tên phải duy nhất, vì tên là khoá nhận dạng của chi tiết trong kết quả.
        foreach (var p in usable) p.Name = UniqueName(p.Name, p);

        Messages.Clear();
        foreach (var p in skipped) Messages.Add($"Bỏ qua {p.Name}: {p.Error ?? "kích thước bằng 0"}");

        _cts = new CancellationTokenSource();
        IsBusy = true;
        Progress = "Đang chuẩn bị Nesting hình dạng thật...";
        ProgressPercent = 0;
        _elapsedNestTime = TimeSpan.Zero;
        _estimatedRemainingTime = null;
        OnPropertyChanged(nameof(ElapsedNestTimeText));
        OnPropertyChanged(nameof(EstimatedRemainingTimeText));
        Status = $"Đang nesting · giới hạn {Settings.EffectiveMaxSeconds:0.#} giây · mục tiêu {Settings.TargetUtilizationPercent:0.#}%...";
        var wallClock = Stopwatch.StartNew();
        var progressClock = RefreshProgressClockAsync(wallClock);
        try
        {
            var groups = usable.GroupBy(p => (Material: MaterialKey(p.Material), Thickness: Math.Round(p.Thickness, 4)))
                .OrderBy(g => g.Key.Material).ThenBy(g => g.Key.Thickness).ToList();
            var processedGroups = groups.Select(group => group.Key).ToHashSet();
            var combined = new NestResult { Strategy = "Nesting theo vật liệu và độ dày" };
            if (previous != null)
            {
                combined.Sheets.AddRange(previous.Sheets.Where(sheet =>
                    sheet.Placements.Count > 0 ||
                    !processedGroups.Contains((MaterialKey(sheet.Material), Math.Round(sheet.Thickness, 4)))));
                combined.Notes.AddRange(previous.Notes);
            }
            var previousInstances = combined.Sheets.SelectMany(sheet => sheet.Placements)
                .GroupBy(placement => placement.PartName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Max(placement => placement.Instance), StringComparer.OrdinalIgnoreCase);
            long completedPlacements = 0;
            var errors = new List<string>();
            int nextSheetIndex = combined.Sheets.Count == 0 ? 1 : combined.Sheets.Max(sheet => sheet.Index) + 1;
            bool cancelled = false;
            bool timeLimitReached = false;
            int nextGroupToProcess = 0;

            for (int groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                if (wallClock.Elapsed.TotalSeconds >= Settings.EffectiveMaxSeconds) { timeLimitReached = true; break; }
                var group = groups[groupIndex];
                if (_cts.Token.IsCancellationRequested) { cancelled = true; break; }
                string materialLabel = group.First().Material.Trim();
                double thickness = group.Key.Thickness;
                Progress = $"Nhóm vật liệu {groupIndex + 1}/{groups.Count}: {materialLabel} · {thickness:0.###} mm · chuẩn bị chi tiết...";
                var groupSheets = validSheets.Where(sh => MaterialKey(sh.Material) == group.Key.Material &&
                    Math.Round(sh.Thickness, 4) == thickness)
                    .OrderBy(sh => sh.Width * sh.Height).ToList();
                var remaining = group.ToDictionary(p => p.Name, p => quantities[p], StringComparer.OrdinalIgnoreCase);
                int firstPriority = group.First().Priority;
                var priorities = group.Any(p => p.Priority != firstPriority)
                    ? group.ToDictionary(p => p.Name, p => p.Priority, StringComparer.OrdinalIgnoreCase) : null;
                var nextInstance = group.ToDictionary(p => p.Name, p => previousInstances.GetValueOrDefault(p.Name), StringComparer.OrdinalIgnoreCase);
                int usedForGroup = 0;
                int sheetAllowance = Settings.MaxSheetsPerMaterial == 0
                    ? int.MaxValue
                    : Math.Max(0, Settings.MaxSheetsPerMaterial - combined.Sheets.Count(sheet =>
                        MaterialKey(sheet.Material) == group.Key.Material && Math.Round(sheet.Thickness, 4) == thickness));

                while (usedForGroup < sheetAllowance && remaining.Values.Any(q => q > 0) &&
                       !_cts.Token.IsCancellationRequested && !timeLimitReached)
                {
                    var defs = group.Where(p => remaining[p.Name] > 0)
                        .Select(p => p.ToDefinition() with { Quantity = remaining[p.Name] }).ToList();
                    NestRun? bestRun = null;
                    SheetPreset? bestPreset = null;
                    SheetResult? bestFirst = null;

                    for (int sheetIndex = 0; sheetIndex < groupSheets.Count; sheetIndex++)
                    {
                        if (_cts.Token.IsCancellationRequested) { cancelled = true; break; }
                        double remainingSeconds = Settings.EffectiveMaxSeconds - wallClock.Elapsed.TotalSeconds;
                        if (remainingSeconds <= 0) { timeLimitReached = true; break; }
                        var preset = groupSheets[sheetIndex];
                        var trialSettings = new NestSettings();
                        trialSettings.FromJson(Settings.ToJson());
                        trialSettings.SheetWidth = preset.Width;
                        trialSettings.SheetHeight = preset.Height;
                        int remainingTrials = Math.Max(1, groups.Count - groupIndex + groupSheets.Count - sheetIndex - 1);
                        trialSettings.MaxSeconds = Math.Max(0.05, remainingSeconds / remainingTrials);
                        string progressPrefix = $"Nhóm {groupIndex + 1}/{groups.Count} · {materialLabel} · {thickness:0.###} mm · khổ {sheetIndex + 1}/{groupSheets.Count}: {preset.Name}";
                        Progress = progressPrefix + " · đang tính phương án...";
                        var progress = new ViewModelProgress<string>(m => Progress = progressPrefix + " · " + m);
                        long remainingInGroup = remaining.Values.Sum(value => (long)value);
                        var percentProgress = new ViewModelProgress<double>(percent =>
                        {
                            long completed = Interlocked.Read(ref completedPlacements);
                            UpdateProgressEstimate(completed, remainingInGroup * percent * 0.35, totalInstances);
                        });
                        // With competing stock sizes only the first sheet enters the result. Score
                        // priority on that sheet, or on the remaining allowance for a single size.
                        int appliedSheets = groupSheets.Count == 1 ? sheetAllowance - usedForGroup : 1;
                        var trial = await NestingService.RunAsync(defs, trialSettings, progress, _cts.Token, percentProgress, appliedSheets);
                        cancelled |= trial.Cancelled;
                        if (trial.Errors.Count > 0)
                        {
                            errors.AddRange(trial.Errors.Select(error =>
                                $"{materialLabel} · {thickness:0.###} mm · {preset.Name}: {error}"));
                            continue;
                        }
                        var first = trial.Result.Sheets.FirstOrDefault(sh => sh.Placements.Count > 0);
                        if (first == null) continue;
                        if (NestingOrchestrator.PreferSheet(first, bestFirst, priorities))
                        {
                            bestRun = trial; bestPreset = preset; bestFirst = first;
                        }
                        if (wallClock.Elapsed.TotalSeconds >= Settings.EffectiveMaxSeconds) { timeLimitReached = true; break; }
                    }

                    if (bestRun == null || bestPreset == null || bestFirst == null) break;
                    var sheetsToApply = groupSheets.Count == 1
                        ? bestRun.Result.Sheets.Where(sh => sh.Placements.Count > 0).Take(sheetAllowance - usedForGroup).ToList()
                        : new List<SheetResult> { bestFirst };

                    int addedInBatch = 0;
                    foreach (var srcSheet in sheetsToApply)
                    {
                        var output = new SheetResult
                        {
                            Index = nextSheetIndex++,
                            Width = srcSheet.Width,
                            Height = srcSheet.Height,
                            Margin = bestRun.Sheet.Margin,
                            Spacing = bestRun.Sheet.Spacing,
                            Material = materialLabel,
                            Thickness = thickness,
                            StockName = bestPreset.Name
                        };
                        foreach (var placement in srcSheet.Placements)
                        {
                            if (!remaining.ContainsKey(placement.PartName) || remaining[placement.PartName] <= 0) continue;
                            remaining[placement.PartName]--;
                            int instance = ++nextInstance[placement.PartName];
                            output.Placements.Add(placement with { Instance = instance });
                        }
                        if (output.Placements.Count == 0) continue;
                        usedForGroup++;
                        addedInBatch++;
                        Interlocked.Add(ref completedPlacements, output.Placements.Count);
                        combined.Sheets.Add(output);
                        combined.Notes.Add($"Tấm {output.Index}: {materialLabel} · {thickness:0.###} mm · {bestPreset.Name} ({bestPreset.Width:0.##} × {bestPreset.Height:0.##} mm).");
                    }
                    if (addedInBatch == 0) break;
                    if (bestRun.Cancelled || _cts.Token.IsCancellationRequested) { cancelled = true; break; }
                    if (timeLimitReached || wallClock.Elapsed.TotalSeconds >= Settings.EffectiveMaxSeconds) { timeLimitReached = true; break; }
                }

                string unplacedReason = timeLimitReached ? "hết giới hạn thời gian"
                    : _cts.Token.IsCancellationRequested ? "đã dừng theo yêu cầu"
                    : usedForGroup >= sheetAllowance ? "đã đạt giới hạn số tấm"
                    : "không vừa khổ phù hợp";
                if (remaining.Values.Any(q => q > 0))
                    foreach (var part in group.Where(p => remaining[p.Name] > 0))
                        combined.Unplaced.Add($"{part.Name}: còn {remaining[part.Name]} / {quantities[part]} chi tiết chưa xếp trong lượt này ({unplacedReason}).");
                combined.Notes.Add($"Nhóm {materialLabel} · {thickness:0.###} mm: đã tạo {usedForGroup} tấm.");
                nextGroupToProcess = groupIndex + 1;
                if (timeLimitReached) break;
            }

            cancelled |= _cts.Token.IsCancellationRequested;
            if (timeLimitReached || cancelled)
            {
                string reason = timeLimitReached ? "hết giới hạn thời gian toàn tác vụ" : "đã dừng theo yêu cầu";
                foreach (var pendingGroup in groups.Skip(nextGroupToProcess))
                    foreach (var part in pendingGroup)
                        combined.Unplaced.Add($"{part.Name}: còn {quantities[part]} / {quantities[part]} chi tiết chưa xếp ({reason}).");
            }
            if (timeLimitReached)
                combined.Notes.Add($"Đã chạm giới hạn {Settings.EffectiveMaxSeconds:0.#} giây; giữ lại kết quả tốt nhất tìm được.");

            wallClock.Stop();
            LastNestDuration = wallClock.Elapsed;
            _workspaceNestSeconds += wallClock.Elapsed.TotalSeconds;
            LastNestAt = DateTime.Now;
            var run = new NestRun(combined, Settings.ToSheet(), errors, cancelled, wallClock.Elapsed, timeLimitReached);
            ShowResult(run, previous, append, processedGroups);
            UpdateActiveGroupSummary();
            lock (_progressSync)
            {
                ProgressPercent = 100;
                UpdateEstimatedRemainingTime();
            }
        }
        finally
        {
            wallClock.Stop();
            await progressClock;
            IsBusy = false;
            Progress = "";
            _cts.Dispose();
            _cts = null;
        }
    }

    private static string MaterialKey(string? material) => (material ?? "").Trim().ToUpperInvariant();

    private void ShowResult(
        NestRun run,
        NestResult? previous,
        bool append,
        IReadOnlySet<(string Material, double Thickness)> processedGroups)
    {
        var r = run.Result;
        var selectedSheetBeforeRun = SelectedSheet;
        bool IsPreservedSheet(SheetResult sheet) =>
            sheet.Placements.Count > 0 ||
            !processedGroups.Contains((MaterialKey(sheet.Material), Math.Round(sheet.Thickness, 4)));
        int priorSheetCount = previous?.Sheets.Count(IsPreservedSheet) ?? 0;
        bool removedEmptySheets = previous != null && priorSheetCount != previous.Sheets.Count;
        int addedSheets = r.Sheets.Count - priorSheetCount;
        var batchUnplaced = r.Unplaced.ToArray();
        if (previous == null || addedSheets > 0 || removedEmptySheets)
        {
            ResetNestingHistory();
            IsProjectDirty = true;
            if (previous == null)
            {
                _manualPlacementErrors.Clear();
                _resultSheet = run.Sheet;
                OnPropertyChanged(nameof(ResultSheet));
                IsEdited = false;
                Sheets.Clear();
            }
            Result = r;
            IsStale = false;
            if (removedEmptySheets)
            {
                foreach (var emptySheet in previous!.Sheets.Where(sheet =>
                             sheet.Placements.Count == 0 &&
                             processedGroups.Contains((MaterialKey(sheet.Material), Math.Round(sheet.Thickness, 4)))))
                {
                    var item = Sheets.FirstOrDefault(sheet => ReferenceEquals(sheet.Sheet, emptySheet));
                    if (item != null) Sheets.Remove(item);
                }
            }
            foreach (var sheet in r.Sheets.Skip(priorSheetCount)) Sheets.Add(new SheetItem(sheet));
            RefreshSheetGroups();
            if (append) UpdateUnplacedFromRemaining();
            Summary = ReportBuilder.Summary(r, _resultSheet ?? run.Sheet);
            SelectedSheet = addedSheets > 0
                ? Sheets[priorSheetCount]
                : Sheets.FirstOrDefault(sheet => ReferenceEquals(sheet, selectedSheetBeforeRun))
                    ?? Sheets.FirstOrDefault();
            if (Sheets.Count == 0) Scene = PreviewScene.Empty(run.Sheet);
            ResetViewRequested?.Invoke();
        }

        foreach (var n in r.Notes.Skip(previous?.Notes.Count ?? 0)) Messages.Add(n);
        foreach (var u in batchUnplaced) Messages.Add("Chưa đặt được: " + u);
        foreach (var e in run.Errors) Messages.Add("KIỂM TRA LỖI: " + e);

        Status = $"Xong sau {run.Elapsed.TotalSeconds:0.0}s" +
                 (run.TimeLimitReached ? " (đã chạm giới hạn thời gian; giữ kết quả tốt nhất)" : run.Cancelled ? " (đã dừng theo yêu cầu)" : "") +
                 (append ? $": thêm {addedSheets} tấm, tổng {r.Sheets.Count} tấm" : $": {r.Sheets.Count} tấm, hiệu suất {r.Utilization:P1}") +
                 (batchUnplaced.Length > 0 ? $", CHƯA ĐẶT ĐƯỢC {batchUnplaced.Length} dòng trong lượt này" : "") +
                 (run.Errors.Count > 0 ? $", {run.Errors.Count} LỖI KIỂM TRA" : "");

        if (run.TimeLimitReached) Toasts.Show(ToastKind.Warning, "Đã hết giới hạn thời gian Nesting", $"Đã giữ {r.Sheets.Count} tấm và phương án tốt nhất tìm được.");
        else if (run.Cancelled) Toasts.Show(ToastKind.Warning, "Đã dừng nesting", $"Đã thêm {addedSheets} tấm từ lượt này.");
        else if (batchUnplaced.Length > 0) Toasts.Show(ToastKind.Warning, $"Còn {batchUnplaced.Length} dòng chưa xếp đủ", "Xem mục Thông báo để biết chi tiết.");
        else if (run.Errors.Count > 0) Toasts.Show(ToastKind.Error, $"{run.Errors.Count} lỗi kiểm tra", run.Errors[0]);
        else Toasts.Show(ToastKind.Success, "Nesting xong", $"Đã thêm {addedSheets} tấm.");
    }

    // ---------- xem trước và chỉnh tay ----------

    private SheetResult? CurrentSheet => SelectedSheet?.Sheet;

    public SheetDefinition DefinitionFor(SheetResult sheet) =>
        sheet.ToDefinition(_resultSheet ?? Settings.ToSheet());

    private IReadOnlyList<string> ValidateResultForExport(NestResult result)
    {
        if (IsStale)
            return new[] { StaleResultExportMessage };

        var errors = _exportCoordinator.ValidateResult(result, DefinitionFor);
        var lockedNames = Parts.Where(part => !part.CanRotate)
            .Select(part => part.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in result.Sheets)
            foreach (var placement in sheet.Placements)
                if (placement.IsRotated && lockedNames.Contains(placement.PartName))
                    errors.Add($"Tấm {sheet.Index}: {placement.PartName} #{placement.Instance} đã xoay dù khóa hướng.");
        return errors;
    }

    public IReadOnlyList<string> GetExportValidationErrors()
    {
        if (Result == null) return Array.Empty<string>();
        if (GetChangedDxfSourceReason() is { } reason) return new[] { reason };
        return ValidateResultForExport(Result);
    }

    private string? GetChangedDxfSourceReason(IEnumerable<PartItem>? candidates = null)
    {
        var changed = (candidates ?? Parts).FirstOrDefault(part => part.Quantity > 0 && part.HasSourceChanged());
        return changed == null ? null : $"Bản vẽ nguồn của {changed.Name} đã thay đổi hoặc không còn đọc được. Hãy quét lại nguồn trước khi tiếp tục.";
    }

    private string? GetDxfInputBlockReason()
    {
        if (Result == null || Result.Sheets.Count == 0) return "Hãy chạy nesting trước khi xuất DXF.";
        if (GetChangedDxfSourceReason() is { } reason)
        {
            return reason;
        }
        return IsStale ? StaleResultExportMessage : null;
    }

    public string? GetDxfExportBlockReason() => GetDxfInputBlockReason();

    private void RebuildScene()
    {
        var errors = CurrentSheet != null && _manualPlacementErrors.TryGetValue(CurrentSheet, out var currentErrors)
            ? currentErrors
            : null;
        Scene = _sceneBuilder.Build(CurrentSheet, _resultSheet, Settings, errors);
        RefreshPlacementSelection();
        SelectedInfo = DescribeSelected();
    }

    private string? RefreshPlacementErrors(SheetResult sheet, IEnumerable<int> indices)
    {
        if (!_manualPlacementErrors.TryGetValue(sheet, out var errors))
        {
            errors = new Dictionary<int, string>();
            _manualPlacementErrors.Add(sheet, errors);
        }

        var definition = DefinitionFor(sheet);
        double spacing = definition.Spacing;
        var affected = indices.Where(i => i >= 0 && i < sheet.Placements.Count).ToHashSet();
        affected.UnionWith(errors.Keys.Where(i => i >= 0 && i < sheet.Placements.Count));
        foreach (int index in affected.ToArray())
        {
            var placement = sheet.Placements[index];
            for (int otherIndex = 0; otherIndex < sheet.Placements.Count; otherIndex++)
            {
                var other = sheet.Placements[otherIndex];
                bool near = !(placement.X >= other.X + other.Width + spacing ||
                              other.X >= placement.X + placement.Width + spacing ||
                              placement.Y >= other.Y + other.Height + spacing ||
                              other.Y >= placement.Y + placement.Height + spacing);
                if (near) affected.Add(otherIndex);
            }
        }

        string? firstError = null;
        foreach (int index in affected)
        {
            string? error = Validator.CheckPlacement(sheet, index, sheet.Placements[index], definition);
            if (error == null) errors.Remove(index);
            else
            {
                errors[index] = error;
                firstError ??= error;
            }
        }
        if (errors.Count == 0) _manualPlacementErrors.Remove(sheet);
        return firstError;
    }

    private void RemovePlacementErrors(SheetResult sheet, IEnumerable<int> removedIndices)
    {
        if (!_manualPlacementErrors.TryGetValue(sheet, out var errors)) return;
        var removed = removedIndices.ToHashSet();
        var updated = errors
            .Where(item => !removed.Contains(item.Key))
            .ToDictionary(item => item.Key - removed.Count(index => index < item.Key), item => item.Value);
        if (updated.Count == 0) _manualPlacementErrors.Remove(sheet);
        else _manualPlacementErrors[sheet] = updated;
    }

    private string DescribeSelected()
    {
        if (CurrentSheet == null || SelectedPlacement < 0 || SelectedPlacement >= CurrentSheet.Placements.Count) return "";
        var p = CurrentSheet.Placements[SelectedPlacement];
        double ang = p.Rotated ? 90 : p.AngleDeg;
        return $"{p.PartName} #{p.Instance} · X {p.X:0.#}, Y {p.Y:0.#} · {p.Width:0.#} x {p.Height:0.#} · xoay {ang:0.#}°";
    }

    /// <summary>Kiểm tra (không ghi) việc đặt chi tiết tại góc dưới-trái (x, y). null = hợp lệ.</summary>
    public string? CheckMove(int index, double x, double y)
    {
        var sheet = CurrentSheet;
        if (sheet == null || _resultSheet == null) return "Không có chi tiết được chọn.";
        return _manualPlacementService.CheckMove(sheet, DefinitionFor(sheet), index, x, y);
    }

    public string? CheckMoveSelected(double dx, double dy)
    {
        var sheet = CurrentSheet;
        if (sheet == null || _resultSheet == null || _selectedPlacementIndices.Count == 0) return "Chưa chọn chi tiết.";
        return _manualPlacementService.CheckMoveSelected(sheet, DefinitionFor(sheet), _selectedPlacementIndices, dx, dy);
    }

    public bool TryMoveSelected(double dx, double dy)
    {
        var sheet = CurrentSheet;
        if (!IsIdle || sheet == null || (dx == 0 && dy == 0)) return false;
        var history = CaptureNestingEdit();
        if (!_manualPlacementService.TryMoveSelected(sheet, DefinitionFor(sheet), _selectedPlacementIndices, dx, dy, out var error))
        {
            Status = "Không thể di chuyển nhóm: " + error;
            Toasts.Show(ToastKind.Warning, "Không thể di chuyển nhóm", error ?? "");
            return false;
        }

        RefreshPlacementErrors(sheet, _selectedPlacementIndices);
        AfterManualEdit(history, $"Đã di chuyển {_selectedPlacementIndices.Count} chi tiết.");
        return true;
    }

    public bool TryDropSelected(double dx, double dy)
    {
        var sheet = CurrentSheet;
        if (!IsIdle || sheet == null || _resultSheet == null || (dx == 0 && dy == 0)) return false;
        var selected = _selectedPlacementIndices.Where(i => i >= 0 && i < sheet.Placements.Count).ToArray();
        if (selected.Length == 0) return false;
        if (CheckMoveSelected(dx, dy) is { } reason)
        {
            Status = reason;
            Toasts.Show(ToastKind.Warning, "Không thể di chuyển", reason);
            return false;
        }

        var history = CaptureNestingEdit();
        foreach (int index in selected)
        {
            var placement = sheet.Placements[index];
            sheet.Placements[index] = PlacementOps.Moved(placement, placement.X + dx, placement.Y + dy);
        }

        RefreshPlacementErrors(sheet, selected);
        AfterManualEdit(history, $"Đã di chuyển {selected.Length} chi tiết.");
        return true;
    }

    public int DuplicateSelectedUntilBlocked(int dx, int dy)
    {
        if (!IsIdle || IsStale || CurrentSheet is not { } sheet || Result == null ||
            Math.Abs(dx) + Math.Abs(dy) != 1 || CheckMoveSelected(0, 0) != null) return 0;

        var selected = _selectedPlacementIndices.ToHashSet();
        var originals = selected.Order().Select(i => sheet.Placements[i]).ToArray();
        var comparer = StringComparer.OrdinalIgnoreCase;
        var placed = Result.Sheets.SelectMany(s => s.Placements).ToLookup(p => p.PartName, comparer);
        var next = new Dictionary<string, int>(comparer);
        int rounds = int.MaxValue;
        foreach (var group in originals.GroupBy(p => p.PartName, comparer))
        {
            var part = Parts.FirstOrDefault(p => comparer.Equals(p.Name, group.Key));
            if (part == null || !part.IsValid) return 0;
            var existing = placed[group.Key];
            rounds = Math.Min(rounds, (part.Quantity - existing.Count()) / group.Count());
            next[group.Key] = existing.Max(p => p.Instance);
        }

        var definition = DefinitionFor(sheet);
        double pitch = definition.Spacing + (dx != 0
            ? originals.Max(p => p.X + p.Width) - originals.Min(p => p.X)
            : originals.Max(p => p.Y + p.Height) - originals.Min(p => p.Y));
        if (pitch <= 0) return 0;
        var sweep = new PlacementSweep(sheet, selected, definition.Spacing);
        NestingEditSnapshot? history = null;
        int copied = 0;
        for (int round = 0; round < rounds; round++)
        {
            double offset = (round + 1d) * pitch;
            if (sweep.IsBlocked(dx * offset, dy * offset)) break;
            var batch = originals.Select(p => PlacementOps.Moved(p, p.X + dx * offset, p.Y + dy * offset)).ToArray();
            if (batch.Any(p => Validator.CheckPlacement(sheet, -1, p, definition) != null)) break;

            history ??= CaptureNestingEdit();
            foreach (var p in batch)
                sheet.Placements.Add(p with { Instance = ++next[p.PartName] });
            copied += batch.Length;
        }
        if (history == null)
        {
            Status = rounds <= 0 ? "Không đủ số lượng để nhân bản cả nhóm." : "Không đủ chỗ để nhân bản theo hướng đã chọn.";
            return 0;
        }
        UpdateUnplacedFromRemaining();
        OnPropertyChanged(nameof(PlacedCount));
        OnPropertyChanged(nameof(RemainingCount));
        OnPropertyChanged(nameof(PartGroups));
        AfterManualEdit(history, $"Đã nhân bản {copied} chi tiết.");
        return copied;
    }

    public bool MoveSelectedUntilBlocked(double dx, double dy)
    {
        var sheet = CurrentSheet;
        if (!IsIdle || sheet == null || _selectedPlacementIndices.Count == 0 || _resultSheet == null) return false;
        var history = CaptureNestingEdit();
        bool moved = _manualPlacementService.MoveSelectedUntilBlocked(sheet, DefinitionFor(sheet), _selectedPlacementIndices, dx, dy);
        if (moved)
        {
            RefreshPlacementErrors(sheet, _selectedPlacementIndices);
            AfterManualEdit(history, $"Đã di chuyển {_selectedPlacementIndices.Count} chi tiết theo vật cản.");
        }
        else if (CheckMoveSelected(0, 0) is { } error)
        {
            RefreshPlacementErrors(sheet, _selectedPlacementIndices);
            RebuildScene();
            Status = "Vị trí hiện tại không hợp lệ: " + error;
            Toasts.Show(ToastKind.Warning, "Kiểm tra vị trí chi tiết", error);
        }
        return moved;
    }

    public int DeleteSelectedPlacements()
    {
        var sheet = CurrentSheet;
        if (!IsIdle || sheet == null) return 0;
        var indices = _selectedPlacementIndices.Where(i => i >= 0 && i < sheet.Placements.Count).OrderDescending().ToArray();
        if (indices.Length == 0 && SelectedPlacement >= 0 && SelectedPlacement < sheet.Placements.Count) indices = new[] { SelectedPlacement };
        if (indices.Length == 0) return 0;
        var history = CaptureNestingEdit();
        foreach (int index in indices) sheet.Placements.RemoveAt(index);
        RemovePlacementErrors(sheet, indices);
        if (_manualPlacementErrors.TryGetValue(sheet, out var errors)) RefreshPlacementErrors(sheet, errors.Keys);
        RenumberInstances();
        UpdateUnplacedFromRemaining();
        OnPropertyChanged(nameof(PartGroups));
        OnPropertyChanged(nameof(PlacedCount));
        OnPropertyChanged(nameof(RemainingCount));
        RefreshSheetItems();
        SetSelectedPlacements(Array.Empty<int>());
        AfterManualEdit(history, $"Đã xóa {indices.Length} chi tiết khỏi tấm.");
        return indices.Length;
    }

    public bool DeleteSelectedSheet()
    {
        if (!IsIdle || Result == null || CurrentSheet == null) return false;
        int sheetIndex = Result.Sheets.IndexOf(CurrentSheet);
        if (sheetIndex < 0) return false;
        var history = CaptureNestingEdit();
        int deletedNumber = CurrentSheet.Index;
        _manualPlacementErrors.Remove(CurrentSheet);
        Result.Sheets.RemoveAt(sheetIndex);

        if (Result.Sheets.Count == 0)
        {
            ClearResult();
        }
        else
        {
            for (int i = 0; i < Result.Sheets.Count; i++)
                Result.Sheets[i].Index = i + 1;
            RenumberInstances();
            RefreshSheetItems();
            UpdateUnplacedFromRemaining();
            OnPropertyChanged(nameof(PlacedCount));
            OnPropertyChanged(nameof(RemainingCount));
            Summary = ReportBuilder.Summary(Result, _resultSheet ?? Settings.ToSheet());
            IsEdited = true;
        }

        RememberNestingEdit(history);
        IsEdited = true;
        IsProjectDirty = true;
        OnPropertyChanged(nameof(PartGroups));
        Status = $"Đã xóa nesting của tấm {deletedNumber}; danh sách chi tiết vẫn được giữ lại.";
        UpdateActiveGroupSummary();
        RaiseCommands();
        return true;
    }

    public void ClearNesting()
    {
        if (!IsIdle || Result == null) return;
        var history = CaptureNestingEdit();
        ClearResult();
        RememberNestingEdit(history);
        IsProjectDirty = true;
        UpdateRemainingQuantities();
        OnPropertyChanged(nameof(PartGroups));
        Status = "Đã xóa toàn bộ kết quả nesting; danh sách Part vẫn được giữ lại.";
    }

    private void AddManualSheetFromDialog()
    {
        if (!IsIdle) return;
        if (!double.IsFinite(Settings.Margin) || Settings.Margin < 0 ||
            !double.IsFinite(Settings.Spacing) || Settings.Spacing < 0)
        {
            _dialogs.ShowWarning("Hãy nhập lề tấm và khoảng cách chi tiết hợp lệ trong Thiết lập.");
            return;
        }
        var choices = _nestingOrchestrator.GetManualSheetPresets(Parts, Settings);
        if (choices.Count == 0)
        {
            _dialogs.ShowMessage("Chưa có khổ tấm phù hợp với chi tiết còn cần xếp. Hãy kiểm tra số lượng còn lại, vật liệu, độ dày và danh mục khổ tấm.");
            return;
        }
        if (_dialogs.PickManualSheet(choices) is { } preset && choices.Contains(preset))
            AddManualSheet(preset);
    }

    public bool AddManualSheet(SheetPreset? chosenPreset = null)
    {
        if (!IsIdle) return false;
        var history = CaptureNestingEdit();
        var preset = chosenPreset ?? SelectedPreset ?? Settings.SheetPresets.FirstOrDefault();
        double width = chosenPreset?.Width ?? SelectedSheet?.Sheet.Width ?? preset?.Width ?? _resultSheet?.Width ?? Settings.SheetWidth;
        double height = chosenPreset?.Height ?? SelectedSheet?.Sheet.Height ?? preset?.Height ?? _resultSheet?.Height ?? Settings.SheetHeight;
        string material = chosenPreset?.Material ?? SelectedSheet?.Material ?? preset?.Material ?? "Chưa phân loại";
        double thickness = chosenPreset?.Thickness ?? SelectedSheet?.Thickness ?? preset?.Thickness ?? 0;
        var definition = new SheetDefinition(width, height, Settings.Margin, Settings.Spacing);
        var sheet = new SheetResult
        {
            Index = (Result?.Sheets.Count ?? 0) + 1,
            Width = width,
            Height = height,
            Margin = definition.Margin,
            Spacing = definition.Spacing,
            Material = material,
            Thickness = thickness,
            StockName = preset?.Name ?? "Đặt thủ công",
            IsModified = true
        };
        if (Result == null)
        {
            Result = new NestResult { Strategy = "Bố trí thủ công" };
            _resultSheet = definition;
            OnPropertyChanged(nameof(ResultSheet));
        }
        Result.Sheets.Add(sheet);
        _resultSheet ??= definition;
        Sheets.Add(new SheetItem(sheet));
        RefreshSheetGroups();
        SelectedSheet = Sheets[^1];
        RememberNestingEdit(history);
        IsEdited = true;
        IsProjectDirty = true;
        Summary = ReportBuilder.Summary(Result, _resultSheet);
        OnPropertyChanged(nameof(PlacedCount));
        OnPropertyChanged(nameof(RemainingCount));
        UpdateActiveGroupSummary();
        Status = $"Đã thêm tấm thủ công {sheet.Index} ({width:0.##} × {height:0.##} mm).";
        return true;
    }

    private void RenumberInstances()
    {
        var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (Result == null) return;
        foreach (var sheet in Result.Sheets)
            for (int i = 0; i < sheet.Placements.Count; i++)
            {
                var p = sheet.Placements[i];
                int instance = next.GetValueOrDefault(p.PartName) + 1;
                next[p.PartName] = instance;
                if (p.Instance != instance) sheet.Placements[i] = p with { Instance = instance };
            }
    }

    private void UpdateUnplacedFromRemaining()
    {
        if (Result == null) return;
        Result.Unplaced.Clear();
        UpdateRemainingQuantities();
        foreach (var part in Parts)
        {
            int remaining = part.RemainingQuantity;
            if (remaining > 0) Result.Unplaced.Add($"{part.Name}: còn {remaining} / {part.Quantity} chi tiết chưa xếp.");
        }
    }

    private void RefreshSheetItems()
    {
        if (Result == null) return;
        int selectedIndex = SelectedSheet == null ? -1 : Sheets.IndexOf(SelectedSheet);
        Sheets.Clear();
        foreach (var sheet in Result.Sheets) Sheets.Add(new SheetItem(sheet));
        RefreshSheetGroups();
        SelectedSheet = selectedIndex >= 0 && selectedIndex < Sheets.Count ? Sheets[selectedIndex] : Sheets.FirstOrDefault();
    }

    private void RefreshSheetGroups(SheetResult? edited = null)
    {
        var selectedSheet = SelectedSheet?.Sheet;
        int firstPatternNumber = Sheets.Count == 0 ? 1 : GetPatternNumberOffsetForActiveGroup() + 1;
        var patterns = NestingPatternGrouping.Group(Sheets, firstPatternNumber);
        if (_activeProjectGroup != null)
            _projectGroupPatternCounts[_activeProjectGroup.Id] = patterns.Count;
        // Moving a unique sheet that stays unique cannot change any other
        // pattern. Keep the sidebar, its selection and other thumbnails alive.
        if (edited != null && SelectedNestingPattern is { Quantity: 1 } current &&
            ReferenceEquals(current.Sheet, edited) && patterns.Any(pattern =>
                pattern.Quantity == 1 && pattern.Name == current.Name &&
                ReferenceEquals(pattern.Representative, current.Representative)))
        {
            current.RefreshPreview();
            OnPropertyChanged(nameof(SelectedSheetGroup));
            UpdateActiveGroupSummary();
            return;
        }
        var groups = Sheets
            .GroupBy(item => (Material: MaterialKey(item.Material), Thickness: Math.Round(item.Thickness, 4)))
            .OrderBy(group => group.First().Material, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Key.Thickness)
            .Select(group =>
            {
                var groupSheets = group.ToList();
                var groupPatterns = patterns.Where(pattern =>
                    MaterialKey(pattern.Material) == group.Key.Material &&
                    Math.Round(pattern.Thickness, 4) == group.Key.Thickness).ToList();
                return new NestingSheetGroup(
                    string.IsNullOrWhiteSpace(group.First().Material) ? "Chưa khai báo vật liệu" : group.First().Material,
                    group.Key.Thickness,
                    groupSheets)
                {
                    Patterns = groupPatterns
                };
            })
            .ToList();

        SheetGroups.Clear();
        foreach (var group in groups) SheetGroups.Add(group);
        UpdateActiveGroupSummary();
        var nextSheet = Sheets.FirstOrDefault(item => ReferenceEquals(item.Sheet, selectedSheet))
            ?? SheetGroups.FirstOrDefault()?.Patterns.FirstOrDefault()?.Representative;
        if (!ReferenceEquals(SelectedSheet, nextSheet))
        {
            SelectedSheet = nextSheet;
            return;
        }

        var selectedGroup = nextSheet == null ? null : SheetGroups.FirstOrDefault(group => group.Sheets.Contains(nextSheet));
        _selectedSheetGroup = selectedGroup;
        _selectedNestingPattern = selectedGroup?.Patterns.FirstOrDefault(pattern => pattern.Sheets.Contains(nextSheet));
        OnPropertyChanged(nameof(SelectedSheetGroup));
        OnPropertyChanged(nameof(SelectedNestingPattern));
        OnPropertyChanged(nameof(SelectedSheetGroupCount));
        OnPropertyChanged(nameof(SelectedSheetGroupPhysicalCount));
        OnPropertyChanged(nameof(SelectedSheetGroupPosition));
    }

    private int GetPatternNumberOffsetForActiveGroup()
    {
        if (_activeProjectGroup == null) return 0;
        int activeIndex = ProjectGroups.IndexOf(_activeProjectGroup);
        if (activeIndex <= 0) return 0;

        int offset = 0;
        for (int index = 0; index < activeIndex; index++)
        {
            var group = ProjectGroups[index];
            if (!_projectGroupPatternCounts.TryGetValue(group.Id, out int patternCount))
            {
                if (!File.Exists(group.Path))
                {
                    patternCount = Math.Max(0, group.SheetCount);
                }
                else
                {
                    try
                    {
                        var snapshot = ProjectStore.LoadWorkspace(group.Path, new NestSettings(), new List<string>());
                        var sheets = snapshot.Result?.Sheets.Select(sheet => new SheetItem(sheet))
                            ?? Enumerable.Empty<SheetItem>();
                        patternCount = NestingPatternGrouping.Group(sheets).Count;
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidDataException(
                            $"Không thể xác định mã tấm của nhóm '{group.Name}': {ex.Message}", ex);
                    }
                }
                _projectGroupPatternCounts[group.Id] = patternCount;
            }
            offset += patternCount;
        }
        return offset;
    }

    /// <summary>Dời chi tiết nếu hợp lệ. Trả về null nếu thành công, ngược lại là lý do (không đổi gì).</summary>
    public string? TryMove(int index, double x, double y)
    {
        var sheet = CurrentSheet;
        if (!IsIdle || sheet == null || _resultSheet == null) return "Không có tấm đang chọn.";
        if (index >= 0 && index < sheet.Placements.Count && sheet.Placements[index].X == x && sheet.Placements[index].Y == y)
            return null;
        var history = CaptureNestingEdit();
        var err = _manualPlacementService.TryMove(sheet, DefinitionFor(sheet), index, x, y);
        if (err != null) { Status = "Không thể đặt ở đó: " + err; Toasts.Show(ToastKind.Warning, "Không thể đặt ở đó", err); return err; }
        var p = sheet.Placements[index];
        RefreshPlacementErrors(sheet, new[] { index });
        AfterManualEdit(history, $"Đã dời {p.PartName} #{p.Instance}.");
        return null;
    }

    /// <summary>Dời part theo một trục tới vị trí xa nhất trước vật cản hoặc mép tấm.</summary>
    public bool MoveUntilBlocked(int index, double dx, double dy)
    {
        var sheet = CurrentSheet;
        if (!IsIdle || sheet == null || _resultSheet == null || index < 0 || index >= sheet.Placements.Count) return false;
        var history = CaptureNestingEdit();
        bool moved = _manualPlacementService.MoveUntilBlocked(sheet, DefinitionFor(sheet), index, dx, dy);
        if (moved)
        {
            RefreshPlacementErrors(sheet, new[] { index });
            AfterManualEdit(history, $"Đã dời {sheet.Placements[index].PartName} #{sheet.Placements[index].Instance} đến vị trí tối đa.");
        }
        return moved;
    }

    public string? CheckManualPlacement(PartItem part, double centerX, double centerY)
    {
        string? error = BuildManualPlacementCandidate(part, centerX, centerY, out var sheet, out var definition,
            out var candidate, out _);
        if (error != null) return error;
        return Validator.CheckPlacement(sheet, -1, candidate, definition);
    }

    /// <summary>Thả một chi tiết vào vị trí hợp lệ trên tấm.</summary>
    public bool TryPlaceManually(PartItem part, double centerX, double centerY)
    {
        if (!IsIdle) return false;
        string? error = BuildManualPlacementCandidate(part, centerX, centerY, out var sheet, out var definition,
            out var candidate, out bool createResult);
        error ??= Validator.CheckPlacement(sheet, -1, candidate, definition);
        if (error != null)
        {
            Status = error;
            Toasts.Show(ToastKind.Warning, "Không thể đặt chi tiết", error);
            return false;
        }

        var history = CaptureNestingEdit();
        if (!createResult && SelectedSheet == null)
            SelectedSheet = Sheets.FirstOrDefault(item => ReferenceEquals(item.Sheet, sheet));
        if (createResult)
        {
            _resultSheet = definition;
            var manualResult = new NestResult { Strategy = "Bố trí thủ công" };
            manualResult.Sheets.Add(sheet);
            Result = manualResult;
            Sheets.Clear();
            Sheets.Add(new SheetItem(sheet));
            RefreshSheetGroups();
            SelectedSheet = Sheets[0];
            IsStale = false;
        }
        sheet.Placements.Add(candidate);
        RefreshPlacementErrors(sheet, new[] { sheet.Placements.Count - 1 });
        OnPropertyChanged(nameof(PlacedCount));
        OnPropertyChanged(nameof(RemainingCount));
        int sheetIndex = Sheets.IndexOf(SelectedSheet!);
        if (sheetIndex >= 0)
        {
            Sheets[sheetIndex] = new SheetItem(sheet);
            RefreshSheetGroups();
            SelectedSheet = Sheets[sheetIndex];
        }
        if (Result != null)
        {
            UpdateUnplacedFromRemaining();
            OnPropertyChanged(nameof(PartGroups));
        }
        SelectedPlacement = sheet.Placements.Count - 1;
        AfterManualEdit(history, $"Đã đặt thủ công {part.Name} #{candidate.Instance}.");
        return true;
    }

    private string? BuildManualPlacementCandidate(PartItem part, double centerX, double centerY,
        out SheetResult sheet, out SheetDefinition definition, out Placement candidate, out bool createResult)
    {
        sheet = null!;
        definition = null!;
        candidate = null!;
        createResult = false;
        if (!IsIdle || !part.IsValid || part.Quantity <= 0 || string.IsNullOrWhiteSpace(part.Name))
            return "Chi tiết không hợp lệ hoặc ứng dụng đang bận.";
        if (IsStale)
            return "Kết quả đã cũ; hãy chạy nesting lại trước khi tiếp tục đặt thủ công.";
        var source = part.ToDefinition();
        var targetSheet = SelectedSheet?.Sheet ?? Result?.Sheets.FirstOrDefault();
        if (Result != null && targetSheet == null) return "Không có tấm đang chọn.";

        var preset = part.AssignedPreset ?? SelectedPreset;
        string partMaterial = string.IsNullOrWhiteSpace(part.Material) ? preset?.Material ?? "" : part.Material;
        double partThickness = part.Thickness > 0 ? part.Thickness : preset?.Thickness ?? 0;
        if (targetSheet != null &&
            ((!string.IsNullOrWhiteSpace(partMaterial) && !string.Equals(MaterialKey(targetSheet.Material), MaterialKey(partMaterial), StringComparison.Ordinal)) ||
             (partThickness > 0 && Math.Abs(targetSheet.Thickness - partThickness) > 1e-4)))
            return "Vật liệu hoặc độ dày của chi tiết không khớp với tấm đang chọn.";
        double width = targetSheet?.Width ?? preset?.Width ?? Settings.SheetWidth;
        double height = targetSheet?.Height ?? preset?.Height ?? Settings.SheetHeight;
        string material = targetSheet?.Material ?? partMaterial;
        double thickness = targetSheet?.Thickness ?? partThickness;
        int alreadyPlaced = Result?.Sheets.SelectMany(s => s.Placements)
            .Count(p => string.Equals(p.PartName, part.Name, StringComparison.OrdinalIgnoreCase)) ?? 0;
        if (alreadyPlaced >= part.Quantity)
            return $"Đã đặt đủ số lượng của {part.Name}.";

        definition = targetSheet != null
            ? DefinitionFor(targetSheet)
            : new SheetDefinition(width, height, Settings.Margin, Settings.Spacing);
        double partWidth = source.Width, partHeight = source.Height;
        candidate = new Placement(part.Name, alreadyPlaced + 1, centerX - partWidth / 2, centerY - partHeight / 2,
            partWidth, partHeight, false, source.Shape, 0, partWidth * partHeight);
        if (source.Shape != null)
        {
            var outline = PlacementOutline.For(candidate);
            if (!outline.Reliable) return $"Không thể đặt {part.Name}: contour không hợp lệ.";
            if (outline.Area > 0) candidate = candidate with { Area = outline.Area };
        }
        createResult = Result == null;
        sheet = createResult
            ? new SheetResult
            {
                Index = 1,
                Width = width,
                Height = height,
                Margin = definition.Margin,
                Spacing = definition.Spacing,
                Material = material,
                Thickness = thickness,
                StockName = preset?.Name ?? "Đặt thủ công"
            }
            : targetSheet!;
        return null;
    }

    public void MirrorSelected()
        => MirrorSelected(null);

    public void MirrorSelectedAt(double x, double y)
        => MirrorSelected((x, y));

    private void MirrorSelected((double X, double Y)? anchor)
    {
        var sheet = CurrentSheet;
        if (!IsIdle || sheet == null || SelectedPlacement < 0 || SelectedPlacement >= sheet.Placements.Count) return;
        var history = CaptureNestingEdit();
        var index = SelectedPlacement;
        var before = sheet.Placements[index];
        double anchorX = anchor?.X ?? before.X + before.Width / 2;
        double anchorY = anchor?.Y ?? before.Y + before.Height / 2;
        var candidate = PlacementOps.Mirrored(before, anchorX, anchorY);
        sheet.Placements[index] = candidate;
        string? error = RefreshPlacementErrors(sheet, new[] { index });
        AfterManualEdit(history, $"Đã lật {sheet.Placements[index].PartName} #{sheet.Placements[index].Instance} theo trục dọc.");
        if (error != null)
        {
            Status = "Đã lật tại vị trí không hợp lệ: " + error;
            Toasts.Show(ToastKind.Warning, "Vị trí không hợp lệ", error);
        }
    }

    public void RotateSelected()
        => RotateSelected(null);

    public void RotateSelectedAt(double x, double y)
        => RotateSelected((x, y));

    private void RotateSelected((double X, double Y)? anchor)
    {
        var s = CurrentSheet;
        if (!IsIdle || s == null || _resultSheet == null || SelectedPlacement < 0 || SelectedPlacement >= s.Placements.Count) return;
        var index = SelectedPlacement;
        var before = s.Placements[index];
        if (Parts.Any(part => !part.CanRotate &&
            string.Equals(part.Name, before.PartName, StringComparison.OrdinalIgnoreCase)))
        {
            Status = $"Chi tiết {before.PartName} đang khóa hướng xoay.";
            Toasts.Show(ToastKind.Warning, "Không thể xoay chi tiết", Status);
            return;
        }
        double anchorX = anchor?.X ?? before.X + before.Width / 2;
        double anchorY = anchor?.Y ?? before.Y + before.Height / 2;
        var candidate = PlacementOps.Rotated90(before, anchorX, anchorY);
        var history = CaptureNestingEdit();
        s.Placements[index] = candidate;
        string? error = RefreshPlacementErrors(s, new[] { index });
        AfterManualEdit(history, $"Đã xoay {s.Placements[index].PartName} #{s.Placements[index].Instance} thêm 90°.");
        if (error != null)
        {
            Status = "Đã xoay tại vị trí không hợp lệ: " + error;
            Toasts.Show(ToastKind.Warning, "Vị trí không hợp lệ", error);
        }
    }

    private void AfterManualEdit(NestingEditSnapshot before, string msg)
    {
        RememberNestingEdit(before);
        IsEdited = true;
        IsProjectDirty = true;
        if (CurrentSheet is { } sheet)
        {
            sheet.IsModified = true;
            var item = Sheets.FirstOrDefault(candidate => ReferenceEquals(candidate.Sheet, sheet));
            item?.RefreshPreview();
        }
        RefreshSheetGroups(CurrentSheet);
        int[] keep = _selectedPlacementIndices.ToArray();
        int primary = SelectedPlacement;
        RebuildScene();
        SetSelectedPlacements(keep, primary);
        if (Result != null && _resultSheet != null) Summary = ReportBuilder.Summary(Result, _resultSheet);
        Status = msg;
    }

    // ---------- xuất ----------

    public void ExportDxf() => ExportDxf(new DxfExportOptions
    {
        FileLayout = DxfFileLayout.MultipleFiles,
        PartLayerName = "Cut"
    });

    public void ExportDxf(DxfExportOptions options) => ExportDxf(options, SelectedSheetGroup);

    public void ExportDxf(DxfExportOptions options, NestingSheetGroup? group, bool allMaterials = false)
    {
        options = options with { ProductionLayers = true };
        if (GetDxfExportBlockReason() is { } blocked)
        {
            Status = $"Không thể xuất DXF. {blocked}";
            Toasts.Show(ToastKind.Warning, "Không thể xuất DXF", blocked);
            return;
        }
        if (Result == null || _resultSheet == null) return;
        var exportGroups = allMaterials ? SheetGroups.ToArray() : group != null ? [group] : [];
        if (exportGroups.Length == 0 || exportGroups.Any(candidate => !SheetGroups.Contains(candidate) ||
            candidate.Patterns.Count == 0 || candidate.Sheets.Any(item => !Result.Sheets.Contains(item.Sheet))))
        {
            const string message = "Không thể xuất DXF vì nhóm tấm được chọn không hợp lệ.";
            Status = message;
            Toasts.Show(ToastKind.Warning, "Không thể xuất DXF", message);
            return;
        }

        var patterns = exportGroups.SelectMany(candidate => candidate.Patterns).ToArray();
        var exportResult = new NestResult { Strategy = Result.Strategy };
        exportResult.Sheets.AddRange(exportGroups.SelectMany(candidate => candidate.Sheets).Select(item => item.Sheet));
        var errors = ValidateResultForExport(exportResult);
        if (errors.Count > 0)
        {
            string message = $"Không thể xuất DXF. {errors[0]}";
            Status = message;
            Toasts.Show(ToastKind.Warning, "Không thể xuất DXF", errors[0]);
            return;
        }
        string? destination = _dialogs.PickFolder("Chọn thư mục để xuất DXF theo mẫu tấm");
        if (destination == null) return;
        try
        {
            var targets = allMaterials ? Array.Empty<string>() : options.FileLayout == DxfFileLayout.SingleFile
                ? new[] { ExportService.CombinedPath(destination, patterns) }
                : patterns.Length == 1 ? new[] { ExportService.PatternPath(destination, patterns[0]) } : Array.Empty<string>();
            var existing = targets
                .Where(File.Exists).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (existing.Count > 0 &&
                !_dialogs.ConfirmDestructive("Ghi đè DXF",
                    $"Thư mục đã có {existing.Count} file DXF cùng tên. Ghi đè các file này?", "Ghi đè"))
                return;
            var modified = patterns.Where(pattern => pattern.HasModifiedSheets)
                .Select(pattern => $"• {pattern.Name} ({pattern.ModifiedSheetCount}/{pattern.Quantity} tấm)").ToArray();
            if (modified.Length > 0 &&
                !_dialogs.ConfirmExport("Các bản xếp sau đã chỉnh sửa. Xuất DXF theo bố trí hiện tại?\n\n" + string.Join("\n", modified)))
                return;
            if (GetDxfExportBlockReason() is { } changed)
            {
                Fail($"Không thể xuất DXF. {changed}");
                return;
            }
            var files = allMaterials ? ExportService.ExportByMaterial(patterns, destination, options)
                : _exportCoordinator.ExportPatterns(patterns, _resultSheet, destination, options, existing);
            string location = Path.GetDirectoryName(files[0])!;
            Status = $"Đã xuất {files.Count} DXF: {location}";
            Toasts.Show(ToastKind.Success, "Đã xuất DXF", $"{files.Count} file trong {location}");
        }
        catch (Exception ex) { Fail("Không xuất được: " + ex.Message); }
    }

    // ---------- dự án ----------

    public void NewProject()
    {
        if (IsProjectDirty && !_dialogs.ConfirmDestructive("Tạo dự án mới",
                "Các thay đổi của dự án hiện tại chưa được lưu. Tạo dự án mới và bỏ các thay đổi này?", "Bỏ thay đổi")) return;
        var group = _projectLifecycleService.CreateEmptyGroup(null, "Nhóm vật liệu 1");
        ResetProject(group, null);
        Status = "Dự án mới.";
    }

    public bool CreateNewProjectFromDialog()
    {
        if (!IsIdle || _dialogs.PickNewProject() is not { } selection) return false;
        string name = selection.Name.Trim();
        if (name.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase))
            name = name[..^ProjectStore.Extension.Length].TrimEnd();
        if (name.Length == 0 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.Contains('/') || name.Contains('\\'))
        {
            Fail("Tên dự án chưa hợp lệ. Hãy nhập tên file và chọn thư mục lưu riêng.");
            return false;
        }

        string fullPath;
        ProjectGroupItem group;
        try
        {
            fullPath = Path.GetFullPath(Path.Combine(selection.Folder, name + ProjectStore.Extension));
            if (File.Exists(fullPath) || Directory.Exists(fullPath))
            {
                Fail("Tên dự án đã tồn tại trong thư mục được chọn. Hãy chọn tên hoặc thư mục khác.");
                return false;
            }
            if (IsProjectDirty && !_dialogs.ConfirmDestructive("Tạo dự án mới",
                    "Dự án hiện tại có thay đổi chưa lưu. Bỏ thay đổi và tạo dự án mới?", "Bỏ thay đổi")) return false;

            group = _projectLifecycleService.CreateGroupForProject(fullPath, "Nhóm vật liệu 1");
            _projectLifecycleService.SaveEmptyGroupWorkspace(group, Settings);
            try
            {
                _projectLifecycleService.SaveProjectIndex(fullPath, new[] { group }, overwrite: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                File.Delete(group.Path);
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            Fail($"Không tạo được dự án: {ex.Message}");
            return false;
        }

        ResetProject(group, fullPath);
        Status = $"Đã tạo dự án: {fullPath}";
        Toasts.Show(ToastKind.Success, "Đã tạo dự án", name);
        TrackRecentProject(fullPath);
        return true;
    }

    private void ResetProject(ProjectGroupItem group, string? path)
    {
        Cam.Reset();
        Parts.Clear();
        ClearResult();
        _workspaceNestSeconds = 0;
        LastNestDuration = TimeSpan.Zero;
        LastNestAt = null;
        ProjectGroups.Clear();
        _projectGroupPatternCounts.Clear();
        ProjectGroups.Add(group);
        _activeProjectGroup = group;
        _syncingProjectGroups = true;
        SelectedProjectGroup = group;
        _syncingProjectGroups = false;
        NewProjectGroupName = "";
        ProjectPath = path;
        Messages.Clear();
        IsProjectDirty = false;
        OnPropertyChanged(nameof(Title));
        RaiseCommands();
    }

    private void ClearResult()
    {
        _manualPlacementErrors.Clear();
        Result = null;
        _resultSheet = null;
        OnPropertyChanged(nameof(ResultSheet));
        _selectedPlacementIndices.Clear();
        SelectedPlacement = -1;
        OnPropertyChanged(nameof(SelectedPlacementIndices));
        Sheets.Clear();
        RefreshSheetGroups();
        SelectedSheet = null;
        Scene = PreviewScene.Empty(Settings.ToSheet());
        IsStale = false;
        IsEdited = false;
        Summary = "";
        UpdateRemainingQuantities();
    }

    public bool OpenProjectDialog()
    {
        if (!IsIdle) return false;
        var f = _dialogs.PickOpenFile("Mở dự án", "Cyclone Nest2D (*.nest2d)|*.nest2d");
        return f != null && OpenProject(f);
    }

    private void OpenRecentProject(object? parameter)
    {
        if (!IsIdle || parameter is not RecentProject project) return;
        if (string.Equals(ProjectPath, project.Path, StringComparison.OrdinalIgnoreCase)) return;
        if (!File.Exists(project.Path))
        {
            _dialogs.ShowMessage($"Không tìm thấy dự án tại {project.Path}. Nếu đã di chuyển file, dùng Mở dự án để chọn vị trí mới.");
            return;
        }
        OpenProject(project.Path);
    }

    private void TrackRecentProject(string path)
    {
        try { _projectHistory.Track(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toasts.Show(ToastKind.Warning, "Không thể lưu lịch sử dự án", ex.Message);
        }
    }

    public bool OpenProject(string path)
    {
        if (IsProjectDirty && !_dialogs.ConfirmDestructive("Mở dự án khác",
                "Các thay đổi của dự án hiện tại chưa được lưu. Mở dự án khác và bỏ các thay đổi này?", "Bỏ thay đổi"))
            return false;
        try
        {
            var problems = new List<string>();
            string fullPath = Path.GetFullPath(path);
            bool isProjectIndex = ProjectStore.IsProjectIndex(fullPath);
            List<ProjectGroupItem>? groups = null;
            ProjectStore.WorkspaceSnapshot? legacySnapshot = null;
            NestSettings? legacySettings = null;
            if (isProjectIndex)
                groups = _projectLifecycleService.BuildProjectGroupsFromIndex(fullPath, problems);
            else
            {
                legacySettings = new NestSettings();
                legacySnapshot = ProjectStore.LoadWorkspace(fullPath, legacySettings, problems);
            }

            ProjectGroups.Clear();
            _projectGroupPatternCounts.Clear();
            if (isProjectIndex)
            {
                Cam.Reset();
                foreach (var group in groups!)
                    ProjectGroups.Add(group);
                ProjectPath = fullPath;
                _activeProjectGroup = null;
                _syncingProjectGroups = true;
                SelectedProjectGroup = null;
                _syncingProjectGroups = false;
                Parts.Clear();
                ClearResult();
                foreach (var group in ProjectGroups.Where(group => File.Exists(group.Path)))
                {
                    try
                    {
                        _activeProjectGroup = group;
                        LoadProjectGroup(group, problems);
                        _syncingProjectGroups = true;
                        SelectedProjectGroup = group;
                        _syncingProjectGroups = false;
                        break;
                    }
                    catch (Exception ex)
                    {
                        _activeProjectGroup = null;
                        problems.Add($"Không mở được nhóm '{group.Name}': {ex.Message}");
                    }
                }
                if (_activeProjectGroup == null)
                    NewProjectGroupName = "";
            }
            else
            {
                Settings.FromJson(legacySettings!.ToJson());
                OnPropertyChanged(nameof(Presets));
                _preset = Settings.SheetPresets.FirstOrDefault(preset =>
                    Math.Abs(preset.Width - Settings.SheetWidth) < 1e-6 &&
                    Math.Abs(preset.Height - Settings.SheetHeight) < 1e-6);
                OnPropertyChanged(nameof(SelectedPreset));
                var snapshot = legacySnapshot!;
                var legacyGroup = _projectLifecycleService.CreateLegacyGroup(fullPath, snapshot.Parts, snapshot.Result);
                ProjectGroups.Add(legacyGroup);
                ProjectPath = fullPath;
                _activeProjectGroup = legacyGroup;
                _syncingProjectGroups = true;
                SelectedProjectGroup = legacyGroup;
                _syncingProjectGroups = false;
                RestoreWorkspace(snapshot, problems);
            }
            Messages.Clear();
            PostMessages(problems);
            SelectedPart = Parts.Count > 0 ? Parts[0] : null;
            IsProjectDirty = false;
            OnPropertyChanged(nameof(Title));
            RaiseCommands();
            Status = $"Đã mở dự án: {ProjectGroups.Count} nhóm, {Parts.Count} chi tiết đang mở" +
                     (problems.Count > 0 ? $", {problems.Count} vấn đề (xem Thông báo)." : ".");
            TrackRecentProject(fullPath);
            return true;
        }
        catch (Exception ex) { Fail("Không mở được dự án: " + ex.Message); return false; }
    }

    public bool SaveProject(bool saveAs)
    {
        string? path = ProjectPath;
        if (saveAs || path == null)
        {
            path = _dialogs.PickSaveFile("Lưu dự án", "Cyclone Nest2D (*.nest2d)|*.nest2d", "du_an" + ProjectStore.Extension);
            if (path == null) return false;
            if (!path.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase)) path += ProjectStore.Extension;
        }
        try
        {
            string fullPath = Path.GetFullPath(path);
            UpdateActiveGroupSummary();
            var groups = ProjectGroups.Select(group => new ProjectGroupItem(group.Id, group.Name, group.Path)
            {
                PartCount = group.PartCount,
                SheetCount = group.SheetCount,
                Metrics = group.Metrics
            }).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            using var saveLock = new FileStream(fullPath + ".saving", FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.DeleteOnClose);
            _projectLifecycleService.PrepareSave(ProjectPath, fullPath, groups, _activeProjectGroup?.Id);

            var active = groups.FirstOrDefault(group => group.Id == _activeProjectGroup?.Id);
            if (active != null)
            {
                if (string.IsNullOrWhiteSpace(active.Path) ||
                    string.Equals(Path.GetFullPath(active.Path), fullPath, StringComparison.OrdinalIgnoreCase))
                    active.Path = _projectLifecycleService.BuildChildProjectPath(fullPath, active.Id);
                active.PartCount = Parts.Count;
                active.SheetCount = Result?.Sheets.Count ?? 0;
                _projectLifecycleService.SaveActiveWorkspace(active, Settings, Parts, Result, _resultSheet,
                    IsStale, IsEdited, LastNestDuration, LastNestAt,
                    Cam.ForSave(SheetGroups.SelectMany(group => group.Patterns), DefinitionFor));
            }
            _projectLifecycleService.SaveProjectIndex(fullPath, groups);
            for (int i = 0; i < groups.Count; i++)
                ProjectGroups[i].Path = groups[i].Path;
            ProjectPath = fullPath;
            UpdateActiveGroupSummary();
            IsProjectDirty = false;
            OnPropertyChanged(nameof(Title));
            RaiseCommands();
            Status = "Đã lưu dự án: " + fullPath;
            Toasts.Show(ToastKind.Success, "Đã lưu dự án", Path.GetFileName(fullPath));
            TrackRecentProject(fullPath);
            return true;
        }
        catch (Exception ex) { Fail("Không lưu được dự án: " + ex.Message); return false; }
    }

    public bool CreateProjectGroup(string name)
    {
        if (ProjectPath == null && !SaveProject(true)) return false;
        if (IsProjectDirty && !SaveProject(false)) return false;

        if (!_projectLifecycleService.TryCreateGroup(ProjectGroups, ProjectPath, name, _dialogs, out var group, out var message))
        {
            if (!string.IsNullOrEmpty(message)) Status = message;
            return false;
        }

        _projectLifecycleService.SaveEmptyGroupWorkspace(group!, Settings);
        ProjectGroups.Add(group!);
        IsProjectDirty = true;
        NewProjectGroupName = "";
        SelectedProjectGroup = group!;
        SaveProject(false);
        return true;
    }

    public bool RenameProjectGroup(ProjectGroupItem? group, string name)
    {
        if (!_projectLifecycleService.TryRenameGroup(ProjectGroups, group, name, _dialogs, out var message))
        {
            if (!string.IsNullOrEmpty(message)) Status = message;
            return false;
        }

        NewProjectGroupName = "";
        IsProjectDirty = true;
        OnPropertyChanged(nameof(Title));
        return SaveProject(false);
    }

    public bool DuplicateProjectGroup()
    {
        var source = _activeProjectGroup;
        if (source == null || ProjectPath == null) return false;
        if (!SaveProject(false)) return false;

        if (!_projectLifecycleService.TryDuplicateGroup(ProjectGroups, ProjectPath, source, out var duplicate, out var message))
        {
            if (!string.IsNullOrEmpty(message)) Status = message;
            return false;
        }

        ProjectGroups.Add(duplicate!);
        IsProjectDirty = true;
        SelectedProjectGroup = duplicate!;
        return SaveProject(false);
    }

    public bool RemoveProjectGroup(ProjectGroupItem? group)
    {
        if (!_projectLifecycleService.TryRemoveGroup(ProjectGroups, group, _dialogs, out var reason))
        {
            if (!string.IsNullOrEmpty(reason) && reason != "Người dùng hủy bỏ") Status = reason;
            return false;
        }

        if (group == _activeProjectGroup)
        {
            var next = ProjectGroups.First(other => other != group);
            SelectedProjectGroup = next;
        }
        string removedGroupId = group!.Id;
        ProjectGroups.Remove(group);
        _projectGroupPatternCounts.Remove(removedGroupId);
        RefreshSheetGroups();
        IsProjectDirty = true;
        RaiseCommands();
        return SaveProject(false);
    }

    private void ActivateProjectGroup(ProjectGroupItem group)
    {
        if (ReferenceEquals(group, _activeProjectGroup)) return;
        var previous = _activeProjectGroup;
        if (ProjectPath == null)
        {
            _dialogs.ShowMessage("Hãy lưu dự án trước khi chuyển hoặc tạo nhóm vật liệu.");
            RestoreSelectedProjectGroup(previous);
            return;
        }
        try
        {
            if (!SaveProject(false)) { RestoreSelectedProjectGroup(previous); return; }

            if (!File.Exists(group.Path))
                throw new FileNotFoundException($"Không tìm thấy file nhóm '{group.Name}'.", group.Path);
            _activeProjectGroup = group;
            var problems = new List<string>();
            LoadProjectGroup(group, problems);
            Messages.Clear();
            PostMessages(problems);
            IsProjectDirty = false;
            NewProjectGroupName = group.Name;
            OnPropertyChanged(nameof(Title));
            RaiseCommands();
            Status = $"Đang mở nhóm {group.Name}: {Parts.Count} chi tiết, {Sheets.Count} tấm.";
        }
        catch (Exception ex)
        {
            _dialogs.ShowMessage("Không mở được nhóm: " + ex.Message);
            _activeProjectGroup = previous;
            RestoreSelectedProjectGroup(previous);
        }
    }

    private void RestoreSelectedProjectGroup(ProjectGroupItem? group)
    {
        _projectLifecycleService.RestoreSelectedProjectGroup(group, value =>
        {
            _syncingProjectGroups = true;
            SelectedProjectGroup = value;
            _syncingProjectGroups = false;
            OnPropertyChanged(nameof(Title));
        });
    }

    private void LoadProjectGroup(ProjectGroupItem group, List<string> problems)
    {
        var settings = new NestSettings();
        var snapshot = ProjectStore.LoadWorkspace(group.Path, settings, problems);
        Settings.FromJson(settings.ToJson());
        OnPropertyChanged(nameof(Presets));
        _preset = Settings.SheetPresets.FirstOrDefault(preset =>
            Math.Abs(preset.Width - Settings.SheetWidth) < 1e-6 &&
            Math.Abs(preset.Height - Settings.SheetHeight) < 1e-6);
        OnPropertyChanged(nameof(SelectedPreset));
        RestoreWorkspace(snapshot, problems);
        group.PartCount = Parts.Count;
        group.SheetCount = Sheets.Count;
        NewProjectGroupName = group.Name;
    }

    private void RestoreWorkspace(ProjectStore.WorkspaceSnapshot snapshot, List<string> problems)
    {
        Cam.Reset(snapshot.CamPlans);
        Parts.Clear();
        ClearResult();
        _parts.AppendBatch(snapshot.Parts);
        LinkAllMatchingParts();
        _workspaceNestSeconds = snapshot.TotalNestSeconds;
        LastNestDuration = snapshot.LastNestDuration;
        LastNestAt = snapshot.LastNestAt;
        if (snapshot.Result != null && snapshot.ResultSheet != null)
        {
            Result = snapshot.Result;
            _resultSheet = snapshot.ResultSheet;
            OnPropertyChanged(nameof(ResultSheet));
            IsStale = snapshot.IsStale;
            IsEdited = snapshot.IsEdited;
            Sheets.Clear();
            foreach (var sheet in snapshot.Result.Sheets) Sheets.Add(new SheetItem(sheet));
            RefreshSheetGroups();
            Summary = ReportBuilder.Summary(snapshot.Result, snapshot.ResultSheet);
            SelectedSheet = Sheets.FirstOrDefault();
        }
        SelectedPart = Parts.FirstOrDefault();
        if (Sheets.Count == 0) Scene = PreviewScene.Empty(Settings.ToSheet());
        UpdateActiveGroupSummary();
        IsProjectDirty = false;
    }

    private void UpdateActiveGroupSummary()
    {
        if (_activeProjectGroup != null)
            _activeProjectGroup.Metrics = GroupMetrics.From(Parts, Result,
                _projectGroupPatternCounts.GetValueOrDefault(_activeProjectGroup.Id), _workspaceNestSeconds, LastNestDuration, LastNestAt);
        _projectLifecycleService.UpdateGroupSummary(_activeProjectGroup, Parts.Count, Result?.Sheets.Count ?? 0, NotifyProjectSummary);

    }

    private void NotifyProjectSummary()
    {
        OnPropertyChanged(nameof(ProjectUsage));
        OnPropertyChanged(nameof(ProjectQuantities));
        OnPropertyChanged(nameof(ProjectRemaining));
        OnPropertyChanged(nameof(ProjectPatterns));
        OnPropertyChanged(nameof(ProjectLastTime));
        OnPropertyChanged(nameof(ProjectTotalTime));
        OnPropertyChanged(nameof(ProjectGroupCount));
        OnPropertyChanged(nameof(ProjectPartCount));
        OnPropertyChanged(nameof(ProjectSheetCount));
    }

    private void Fail(string msg)
    {
        Status = msg;
        Messages.Add(msg);
        Toasts.Show(ToastKind.Error, "Có lỗi", msg);
        _dialogs.ShowError(msg);
    }
}
