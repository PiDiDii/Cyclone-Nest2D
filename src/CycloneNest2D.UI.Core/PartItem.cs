using System.Collections.ObjectModel;
using System.Security.Cryptography;
using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public enum PartKind { Dxf, Rect, Template }
public enum StandardPartShape { Rectangle, Circle, Triangle, Polygon, RightTriangle, Trapezoid, Ring }
public enum LayerMode { Cut, Attach, NotCut }

public sealed record LayerModeOption(LayerMode Mode, string Label);

public sealed class LayerItem : ObservableObject
{
    private LayerMode _mode;
    public LayerItem(string name, bool isChecked, string note)
    {
        Name = name;
        _mode = isChecked ? LayerMode.Cut : LayerMode.NotCut;
        Note = note;
    }
    public string Name { get; }
    public int Sequence { get; internal set; }
    /// <summary>Mô tả ngắn, ví dụ "loại tự động" hoặc số hình.</summary>
    public string Note { get; }
    internal Func<bool>? BeforeChange { get; set; }
    public static IReadOnlyList<LayerModeOption> Modes { get; } =
        new[] { new LayerModeOption(LayerMode.Cut, "Cut"), new LayerModeOption(LayerMode.Attach, "Attach"), new LayerModeOption(LayerMode.NotCut, "Not Cut") };

    public LayerMode Mode
    {
        get => _mode;
        set { if (_mode != value && Enum.IsDefined(value) && BeforeChange?.Invoke() != false) Set(ref _mode, value); }
    }

    public bool IsChecked { get => Mode == LayerMode.Cut; set => Mode = value ? LayerMode.Cut : LayerMode.NotCut; }
}

/// <summary>Một dòng trong bảng chi tiết: file DXF hoặc hình chữ nhật nhập tay.</summary>
public sealed class PartItem : ObservableObject
{
    private string _name = "";
    private int _quantity = 1;
    private int _priority = NestingPriority.Default;
    private int _placedQuantity;
    private bool _canRotate = true;
    private bool _flip;
    private double _thickness;
    private double _width, _height;
    private int _sequence;
    private string _material = "";
    private SheetPreset? _sheetPreset;
    private string? _error;
    private string _info = "";
    private string _textInfo = "";
    private DxfPart? _dxf;
    private DxfShape? _templateGeometry;
    private StandardPartShape? _templateShape;
    public double TemplateRatio { get; private init; } = 0.5;
    public bool TemplateUsesDiameter => UsesDiameter(_templateShape);
    public static bool UsesDiameter(StandardPartShape? shape) =>
        shape is StandardPartShape.Circle or StandardPartShape.Polygon or StandardPartShape.Ring;
    private int _templateSides;
    private double _templateSize;

    public event Action<PartItem>? Changed;
    internal event Action<PartItem>? QuantityChanged;
    internal event Action? PriorityChanged;
    internal Func<PartItem, bool>? BeforePlacementChange { get; set; }
    internal Action<string>? WarnInvalidQuantity { get; set; }
    internal Func<string, string>? ResolveName { get; set; }

    private bool CanChangePlacement() => BeforePlacementChange?.Invoke(this) != false;

    public PartKind Kind { get; private init; }
    public string SourcePath { get; private init; } = "";
    public ObservableCollection<LayerItem> Layers { get; } = new();
    public IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();
    internal string DxfMaterialTag => _dxf?.MaterialTag ?? "";
    public bool HasLayers => Kind == PartKind.Dxf && Layers.Count > 0;

    public string Name
    {
        get => _name;
        set
        {
            string name = ResolveName?.Invoke(value) ?? value;
            if (_name == name || !CanChangePlacement() || !Set(ref _name, name)) return;
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(FullNameHint));
            Changed?.Invoke(this);
        }
    }
    public string DisplayName
    {
        get
        {
            int suffix = IsDxf ? Name.IndexOf("_Default_", StringComparison.OrdinalIgnoreCase) : -1;
            return suffix > 0 ? Name[..suffix] : Name;
        }
    }

    public string FullNameHint => IsDxf
        ? $"{Name}\n{Path.GetFileName(SourcePath)}"
        : Name;

    public int Sequence { get => _sequence; private set => Set(ref _sequence, value); }
    public void SetSequence(int value) => Sequence = value;
    public string Material
    {
        get => _material;
        set => UpdateMaterialAssignment(_sheetPreset, value, Thickness);
    }
    public string MaterialThicknessLabel => Thickness <= 0 ? "Chọn vật liệu / độ dày"
        : string.IsNullOrWhiteSpace(Material) ? $"{Thickness:0.###} mm · Chọn vật liệu"
        : $"{Material} · {Thickness:0.###} mm";
    public SheetPreset? AssignedPreset
    {
        get => _sheetPreset;
        set
        {
            if (value == null)
            {
                RelinkPreset(null);
                return;
            }
            if (!Equals(_sheetPreset, value))
                UpdateMaterialAssignment(value, value.Material, value.Thickness, checkStock: true);
        }
    }
    public void AssignPreset(SheetPreset preset) => AssignedPreset = preset;
    public void RestoreMaterialThickness(string material, double thickness) => UpdateMaterialAssignment(null, material, thickness);

    internal void RelinkPreset(SheetPreset? preset)
    {
        if (Equals(_sheetPreset, preset)) return;
        _sheetPreset = preset;
        OnPropertyChanged(nameof(AssignedPreset));
    }

    private void UpdateMaterialAssignment(SheetPreset? preset, string? material, double thickness, bool checkStock = false)
    {
        material = (material ?? "").Trim();
        thickness = Math.Max(0, thickness);
        if (Equals(_sheetPreset, preset) && _material == material && _thickness.Equals(thickness)) return;
        bool stockChanged = checkStock &&
            ((_sheetPreset == null) != (preset == null) ||
             (_sheetPreset != null && preset != null &&
              (!_sheetPreset.Width.Equals(preset.Width) || !_sheetPreset.Height.Equals(preset.Height))));
        if ((_material != material || !_thickness.Equals(thickness) || stockChanged) && !CanChangePlacement()) return;
        _sheetPreset = preset;
        _material = material;
        _thickness = thickness;
        OnPropertyChanged(nameof(AssignedPreset));
        OnPropertyChanged(nameof(Material));
        OnPropertyChanged(nameof(Thickness));
        OnPropertyChanged(nameof(MaterialThicknessLabel));
        Changed?.Invoke(this);
    }
    public int Quantity
    {
        get => _quantity;
        set
        {
            if (value < PlacedQuantity)
            {
                WarnInvalidQuantity?.Invoke($"{Name}: hãy nhập số lượng lớn hơn hoặc bằng số đã xếp ({PlacedQuantity}).");
                return;
            }
            if (!Set(ref _quantity, Math.Max(0, value))) return;
            OnPropertyChanged(nameof(RemainingQuantity));
            OnPropertyChanged(nameof(QuantityProgress));
            QuantityChanged?.Invoke(this);
        }
    }
    /// <summary>Only affects pending copies in future nesting runs, never existing placements.</summary>
    public int Priority
    {
        get => _priority;
        set
        {
            if (Set(ref _priority, Math.Clamp(value, NestingPriority.Lowest, NestingPriority.Highest)))
                PriorityChanged?.Invoke();
        }
    }
    public int PlacedQuantity => _placedQuantity;
    public string QuantityProgress => $"{PlacedQuantity}/{Quantity}";
    /// <summary>Instances currently remaining to place; UI projection only, not persisted as source quantity.</summary>
    public int RemainingQuantity => Math.Max(0, Quantity - PlacedQuantity);
    internal void SetPlacedQuantity(int value)
    {
        if (!Set(ref _placedQuantity, value, nameof(PlacedQuantity))) return;
        OnPropertyChanged(nameof(RemainingQuantity));
        OnPropertyChanged(nameof(QuantityProgress));
    }
    public bool CanRotate { get => _canRotate; set { if (_canRotate != value && CanChangePlacement() && Set(ref _canRotate, value)) Changed?.Invoke(this); } }
    public bool Flip { get => _flip; set { if (_flip != value && CanChangePlacement() && Set(ref _flip, value)) Changed?.Invoke(this); } }
    public double Thickness
    {
        get => _thickness;
        set => UpdateMaterialAssignment(_sheetPreset, Material, value);
    }

    /// <summary>Chữ nhật: sửa được. DXF: tính từ hình, chỉ đọc.</summary>
    public double Width
    {
        get => _width;
        set { if (Kind == PartKind.Rect && !_width.Equals(Math.Max(0, value)) && CanChangePlacement() && Set(ref _width, Math.Max(0, value))) Changed?.Invoke(this); }
    }
    public double Height
    {
        get => _height;
        set { if (Kind == PartKind.Rect && !_height.Equals(Math.Max(0, value)) && CanChangePlacement() && Set(ref _height, Math.Max(0, value))) Changed?.Invoke(this); }
    }

    public bool IsDxf => Kind == PartKind.Dxf;
    public bool IsTemplate => Kind == PartKind.Template;
    public StandardPartShape? TemplateShape => _templateShape;
    public int TemplateSides => _templateSides;
    public double TemplateSize => _templateSize;
    public string KindText => Kind switch
    {
        PartKind.Dxf => Path.GetExtension(SourcePath).Equals(".dwg", StringComparison.OrdinalIgnoreCase) ? "DWG" : "DXF",
        PartKind.Template when _templateShape is { } shape => ShapeLabel(shape, _templateSides),
        _ => "Chữ nhật"
    };
    public string? Error
    {
        get => _error;
        private set
        {
            if (!Set(ref _error, value)) return;
            OnPropertyChanged(nameof(IsValid));
            OnPropertyChanged(nameof(HasDxfError));
        }
    }
    public bool HasDxfError => IsDxf && Error != null;
    internal string? SourceHash => _dxf?.SourceHash;
    internal string? PendingSourceHash { get; set; }
    public string Info { get => _info; private set => Set(ref _info, value); }
    public bool IsValid => Error == null && Width > 0 && Height > 0;
    public DxfShape? Geometry => _dxf?.Geometry ?? _templateGeometry;
    public string TextInfo { get => _textInfo; private set => Set(ref _textInfo, value); }

    public static PartItem NewRect(string name, double w, double h, int qty = 1, bool canRotate = true) =>
        new()
        {
            Kind = PartKind.Rect,
            _name = name,
            _width = w,
            _height = h,
            _quantity = qty,
            _canRotate = canRotate,
            _info = "Hình chữ nhật nhập tay"
        };

    public static PartItem NewTemplate(string name, StandardPartShape shape, double width, double height,
        int sides = 6, int qty = 1, bool canRotate = true, double ratio = 0.5)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Kích thước mẫu phải là số dương hữu hạn.");
        if (UsesDiameter(shape) && Math.Abs(width - height) > 1e-6)
            throw new ArgumentException("Hình tròn và đa giác đều cần kích thước rộng và cao bằng nhau.");
        if (shape == StandardPartShape.Polygon && sides is < 3 or > 24)
            throw new ArgumentOutOfRangeException(nameof(sides), "Đa giác cần từ 3 đến 24 cạnh.");

        if (shape is StandardPartShape.Ring or StandardPartShape.Trapezoid && !(ratio > 0 && ratio < 1))
            throw new ArgumentOutOfRangeException(nameof(ratio), "Kích thước phụ phải nhỏ hơn kích thước chính.");

        var item = new PartItem
        {
            Kind = PartKind.Template,
            _name = name,
            _width = width,
            _height = height,
            _quantity = qty,
            _canRotate = canRotate,
            _templateShape = shape,
            _templateSides = shape == StandardPartShape.Polygon ? sides : 0,
            _templateSize = UsesDiameter(shape) ? width : 0,
            TemplateRatio = ratio,
            _info = $"Thư viện mẫu · {ShapeLabel(shape, sides)}"
        };
        item._templateGeometry = BuildTemplateGeometry(name, shape, width, height, item._templateSides, ratio);
        item._width = item._templateGeometry.Width;
        item._height = item._templateGeometry.Height;
        return item;
    }

    public void ResizeTemplate(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Kích thước mẫu phải là số dương hữu hạn.");
        if (Kind is not (PartKind.Rect or PartKind.Template))
            throw new InvalidOperationException("Chỉ mẫu tiêu chuẩn mới có thể đổi kích thước.");
        if (_width.Equals(width) && _height.Equals(height)) return;
        if (Kind == PartKind.Rect)
        {
            if (!CanChangePlacement()) return;
            Width = width;
            Height = height;
            return;
        }
        if (Kind != PartKind.Template || _templateShape == null)
            throw new InvalidOperationException("Chỉ mẫu tiêu chuẩn mới có thể đổi kích thước.");
        if (TemplateUsesDiameter &&
            Math.Abs(width - height) > 1e-6)
            throw new ArgumentException("Hình tròn và đa giác đều cần kích thước rộng và cao bằng nhau.");
        if (!CanChangePlacement()) return;

        _templateGeometry = BuildTemplateGeometry(Name, _templateShape.Value, width, height, _templateSides, TemplateRatio);
        _templateSize = TemplateUsesDiameter ? width : 0;
        _width = _templateGeometry.Width;
        _height = _templateGeometry.Height;
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Height));
        Changed?.Invoke(this);
    }

    private static string ShapeLabel(StandardPartShape shape, int sides) => shape switch
    {
        StandardPartShape.Circle => "Hình tròn",
        StandardPartShape.Triangle => "Tam giác cân",
        StandardPartShape.RightTriangle => "Tam giác vuông",
        StandardPartShape.Trapezoid => "Hình thang cân",
        StandardPartShape.Ring => "Vành khuyên",
        StandardPartShape.Polygon => $"Đa giác {sides} cạnh",
        _ => "Chữ nhật"
    };

    private static DxfShape BuildTemplateGeometry(string name, StandardPartShape shape, double width, double height, int sides, double ratio)
    {
        var segments = new List<Seg>();
        if (shape is StandardPartShape.Circle or StandardPartShape.Ring)
        {
            segments.Add(new CircleSeg(width / 2, height / 2, width / 2, "PARTS"));
            if (shape == StandardPartShape.Ring)
                segments.Add(new CircleSeg(width / 2, height / 2, width * ratio / 2, "PARTS"));
        }
        else
        {
            int count = shape switch
            {
                StandardPartShape.Rectangle or StandardPartShape.Trapezoid => 4,
                StandardPartShape.Triangle or StandardPartShape.RightTriangle => 3,
                StandardPartShape.Polygon => sides,
                _ => throw new ArgumentOutOfRangeException(nameof(shape))
            };
            var points = new (double X, double Y)[count];
            if (shape == StandardPartShape.Rectangle)
                points = [(0, 0), (width, 0), (width, height), (0, height)];
            else if (shape == StandardPartShape.Triangle)
                points = [(0, 0), (width, 0), (width / 2, height)];
            else if (shape == StandardPartShape.RightTriangle)
                points = [(0, 0), (width, 0), (0, height)];
            else if (shape == StandardPartShape.Trapezoid)
            {
                double inset = width * (1 - ratio) / 2;
                points = [(0, 0), (width, 0), (width - inset, height), (inset, height)];
            }
            else
            {
                double radius = width / 2;
                for (int i = 0; i < count; i++)
                {
                    double angle = -Math.PI / 2 + i * Math.PI * 2 / count;
                    points[i] = (width / 2 + radius * Math.Cos(angle), height / 2 + radius * Math.Sin(angle));
                }
            }
            for (int i = 0; i < points.Length; i++)
            {
                var start = points[i];
                var end = points[(i + 1) % points.Length];
                segments.Add(new LineSeg(start.X, start.Y, end.X, end.Y, "PARTS"));
            }
        }

        return new DxfShape(name, segments, 1,
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["PARTS"] = segments.Count },
            Array.Empty<string>(), 0);
    }

    /// <summary>Đọc file DXF. Ném ngoại lệ nếu file không đọc được (để bên gọi báo lỗi và bỏ qua file).</summary>
    public static PartItem FromDxf(string path, IEnumerable<string>? checkedLayers = null,
        IReadOnlyDictionary<string, LayerMode>? layerModes = null)
    {
        var item = new PartItem { Kind = PartKind.Dxf, SourcePath = path };
        var raw = DxfReader.ReadRaw(path);
        var first = DxfReader.FromRaw(path, raw);
        item._name = first.Name;
        item._quantity = first.Quantity;
        item._thickness = first.NominalThickness ?? 0;
        item._canRotate = first.CanRotate;
        item.LoadSourceGeometry(first, SavedLayerModes(checkedLayers, layerModes), raw);
        return item;
    }

    internal static PartItem ReadDxfForList(string path, IEnumerable<string>? checkedLayers = null,
        IReadOnlyDictionary<string, LayerMode>? layerModes = null)
    {
        try { return FromDxf(path, checkedLayers, layerModes); }
        catch (Exception ex) when (IsDxfReadError(ex))
        {
            var (name, quantity, noRotate, thickness, _) = DxfReader.ParseFileMetadata(Path.GetFileNameWithoutExtension(path));
            var item = new PartItem
            {
                Kind = PartKind.Dxf,
                SourcePath = path,
                _name = name,
                _quantity = quantity,
                _canRotate = !noRotate,
                _thickness = thickness ?? 0
            };
            item.RecoverLayerList(ex.Message, SavedLayerModes(checkedLayers, layerModes));
            return item;
        }
    }

    internal static bool IsDxfReadError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException;

    private static IReadOnlyDictionary<string, LayerMode>? SavedLayerModes(IEnumerable<string>? checkedLayers,
        IReadOnlyDictionary<string, LayerMode>? layerModes) =>
        layerModes ?? checkedLayers?.Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(name => name, _ => LayerMode.Cut, StringComparer.OrdinalIgnoreCase);

    private void LoadSourceGeometry(DxfPart first, IReadOnlyDictionary<string, LayerMode>? layerModes, DxfRaw raw)
    {
        InstallLayers(first.OutputLayers.Select(name => new LayerItem(name, true, CountText(first, name)))
            .Concat(first.ExcludedLayers.Select(name => new LayerItem(name, false, CountText(first, name))))
            .Concat(first.TextOnlyLayers.Select(name => new LayerItem(name, false, CountText(first, name)))), layerModes);
        if (layerModes != null && (Layers.Any(l => l.Mode == LayerMode.Attach) ||
            !first.OutputLayers.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(CheckedLayerNames)))
            ReloadGeometry(notify: false, raw);
        else Apply(first);
    }

    private void InstallLayers(IEnumerable<LayerItem> layers, IReadOnlyDictionary<string, LayerMode>? layerModes)
    {
        foreach (var layer in Layers)
        {
            layer.PropertyChanged -= OnLayerChanged;
            layer.BeforeChange = null;
        }
        Layers.Clear();
        foreach (var layer in layers)
        {
            layer.Sequence = Layers.Count + 1;
            if (layerModes != null) layer.Mode = layerModes.GetValueOrDefault(layer.Name, LayerMode.NotCut);
            layer.BeforeChange = CanChangePlacement;
            layer.PropertyChanged += OnLayerChanged;
            Layers.Add(layer);
        }
        OnPropertyChanged(nameof(HasLayers));
    }

    private void RecoverLayerList(string error, IReadOnlyDictionary<string, LayerMode>? layerModes)
    {
        try
        {
            var raw = DxfReader.ReadRaw(SourcePath);
            var names = raw.Shapes.Select(shape => shape.Layer).Concat(raw.Texts.Select(text => text.Layer))
                .GroupBy(name => name, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key);
            InstallLayers(names.Select(group => new LayerItem(group.Key, false, $"{group.Count()} đối tượng")), layerModes);
            if (CheckedLayerNames.Any())
            {
                ReloadGeometry(notify: false);
                return;
            }
        }
        catch (Exception ex) when (IsDxfReadError(ex)) { }
        SetDxfReadError(error);
    }

    private void OnLayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LayerItem.Mode)) ReloadGeometry();
    }

    public bool RescanDxf()
    {
        if (!IsDxf) return false;
        var previous = Layers.ToDictionary(layer => layer.Name, layer => layer.Mode, StringComparer.OrdinalIgnoreCase);
        try
        {
            var raw = DxfReader.ReadRaw(SourcePath);
            var prepared = PrepareDxfRescan(SourcePath, raw, previous);
            if (!string.Equals(PendingSourceHash ?? SourceHash, raw.SourceHash, StringComparison.Ordinal) &&
                !CanChangePlacement()) return false;
            ApplyDxfRescan(prepared);
        }
        catch (Exception ex) when (IsDxfReadError(ex))
        {
            if (!CanChangePlacement()) return false;
            RecoverLayerList(ex.Message, previous);
            Changed?.Invoke(this);
        }
        return true;
    }

    internal static PartItem PrepareDxfRescan(string path, DxfRaw raw, IReadOnlyDictionary<string, LayerMode> previous)
    {
        var source = DxfReader.FromRaw(path, raw);
        var defaults = source.OutputLayers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chosen = source.OutputLayers.Concat(source.ExcludedLayers).Concat(source.TextOnlyLayers).ToDictionary(name => name,
            name => previous.GetValueOrDefault(name, defaults.Contains(name) ? LayerMode.Cut : LayerMode.NotCut),
            StringComparer.OrdinalIgnoreCase);
        var item = new PartItem { Kind = PartKind.Dxf, SourcePath = path };
        item.LoadSourceGeometry(source, chosen, raw);
        return item;
    }

    internal void ApplyDxfRescan(PartItem prepared)
    {
        InstallLayers(prepared.Layers.Select(layer => new LayerItem(layer.Name, layer.IsChecked, layer.Note)),
            prepared.Layers.ToDictionary(layer => layer.Name, layer => layer.Mode, StringComparer.OrdinalIgnoreCase));
        if (prepared._dxf is { } source) Apply(source);
        else SetDxfReadError(prepared.Error ?? "Không đọc được biên dạng bản vẽ.");
        PendingSourceHash = null;
        Changed?.Invoke(this);
    }

    public IEnumerable<string> CheckedLayerNames => Layers.Where(l => l.IsChecked).Select(l => l.Name);

    private static string CountText(DxfPart p, string layer) =>
        p.Geometry.Layers.TryGetValue(layer, out var n) ? $"{n} hình" : "";

    private void Apply(DxfPart p)
    {
        _dxf = p;
        Warnings = p.Warnings.ToList();
        _width = p.Width;
        _height = p.Height;
        var loops = ShapeOps.Build(p.Geometry);
        var texts = p.Geometry.MarkTexts;
        if (texts.Count == 0)
            TextInfo = "";
        else
        {
            int textCount = texts.Count(text => text.Type == "TEXT");
            int mtextCount = texts.Count(text => text.Type == "MTEXT");
            TextInfo = $"Khắc dấu {textCount} TEXT, {mtextCount} MTEXT khi xuất DXF.";
        }
        Error = loops.Reliable ? null : $"contour {KindText} lỗi — {loops.Problem ?? "không tìm thấy đường biên kín"}.";
        Info = Error == null ? $"{p.Width:0.##} x {p.Height:0.##} mm" : $"Lỗi {KindText} · {Error}";
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(Warnings));
        OnPropertyChanged(nameof(TextInfo));
        OnPropertyChanged(nameof(Geometry));
    }

    private void ReloadGeometry(bool notify = true, DxfRaw? raw = null)
    {
        var names = CheckedLayerNames.ToList();
        if (names.Count == 0)
        {
            SetDxfReadError("Chưa chọn layer Cut.");
        }
        else
        {
            try
            {
                var options = new DxfReadOptions
                {
                    IncludeLayers = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase),
                    AttachLayers = Layers.Where(layer => layer.Mode == LayerMode.Attach).Select(layer => layer.Name)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase)
                };
                Apply(DxfReader.FromRaw(SourcePath, raw ?? DxfReader.ReadRaw(SourcePath), options));
            }
            catch (Exception ex) when (IsDxfReadError(ex)) { SetDxfReadError(ex.Message); }
        }
        if (notify) Changed?.Invoke(this);
    }

    internal bool HasSourceChanged()
    {
        if (!IsDxf || SourceHash is not { Length: > 0 } hash) return false;
        try
        {
            return !string.Equals(hash, ReadSourceHash(SourcePath), StringComparison.Ordinal);
        }
        catch (Exception ex) when (IsDxfReadError(ex)) { return true; }
    }

    internal static string ReadSourceHash(string path)
    {
        using var source = File.OpenRead(path);
        if (source.Length > DxfReader.MaxFileSizeBytes)
            throw new InvalidDataException("Bản vẽ vượt giới hạn kích thước.");
        return Convert.ToHexString(SHA256.HashData(source));
    }


    private void SetDxfReadError(string message)
    {
        _dxf = null;
        _width = _height = 0;
        Warnings = Array.Empty<string>();
        TextInfo = "";
        Error = message;
        Info = $"Lỗi {KindText} · {message}";
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Height));
        OnPropertyChanged(nameof(Warnings));
        OnPropertyChanged(nameof(Geometry));
    }

    /// <summary>Chuyển thành định nghĩa cho engine. Chỉ gọi khi IsValid.</summary>
    public PartDefinition ToDefinition()
    {
        var shape = Geometry;
        if (shape != null && Flip) shape = ShapeOps.MirrorHorizontal(shape);
        return shape != null
            ? new PartDefinition(Name, shape.Width, shape.Height, Quantity, CanRotate, shape, Priority)
            : new PartDefinition(Name, Width, Height, Quantity, CanRotate, Priority: Priority);
    }
}
