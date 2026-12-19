using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

/// <summary>
/// Encapsulates the folder/file import and list management for project parts.
/// </summary>
public sealed class PartManagementService
{
    public const string DrawingFilter = "Bản vẽ DXF/DWG (*.dxf;*.dwg)|*.dxf;*.dwg|DXF (*.dxf)|*.dxf|DWG (*.dwg)|*.dwg";

    internal static IEnumerable<string> DrawingFiles(IEnumerable<string> paths)
    {
        static bool Supported(string p) => p.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) ||
                                           p.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path).Where(Supported).Order(StringComparer.OrdinalIgnoreCase))
                    yield return file;
            }
            else if (Supported(path) && File.Exists(path)) yield return path;
        }
    }

    public void AssignDxfPreset(PartItem part, NestSettings settings, string? labelMaterial = null)
    {
        string tag = labelMaterial ?? part.DxfMaterialTag;
        if (tag.Length == 0 || part.Thickness <= 0) return;

        string? material = settings.SheetPresets.Select(preset => preset.Material.Trim())
            .Where(name => name.Length > 0 && !name.Equals("Chưa phân loại", StringComparison.OrdinalIgnoreCase) &&
                (tag.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                 (labelMaterial == null && tag.StartsWith(name + "_", StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(name => name.Length)
            .FirstOrDefault();
        if (material == null) return;
        part.Material = material;

        bool canRotate = settings.AllowRotation && part.CanRotate;
        var match = settings.SheetPresets
            .Where(preset => preset.Material.Trim().Equals(material, StringComparison.OrdinalIgnoreCase) &&
                Math.Round(preset.Thickness, 4) == Math.Round(part.Thickness, 4) &&
                FitsStock(part, preset, settings.Margin, canRotate))
            .OrderBy(preset => preset.Width * preset.Height)
            .FirstOrDefault();
        if (match != null) part.AssignPreset(match);
    }

    public List<PartItem> ExtractDrawing(CombinedDrawing drawing, string projectPath, NestSettings settings)
    {
        var selected = drawing.Labels.Where(l => l.Include).ToArray();
        if (selected.Length == 0 || selected.Any(l => !l.Parse(out _, out _) || l.GroupId is not int id || id < 1 || id > drawing.Groups.Count))
            throw new InvalidDataException("Hãy chọn hình và nhập đủ thông tin cho từng dòng được chọn.");
        if (selected.Select(l => l.GroupId).Distinct().Count() != selected.Length)
            throw new InvalidDataException("Một hình đang được gán cho nhiều dòng.");
        if (selected.Select(l => l.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selected.Length)
            throw new InvalidDataException("Các dòng nhập trùng mã chi tiết. Hãy đối chiếu tên và số lượng.");
        var folder = Path.Combine(ProjectStore.DataDirectory(projectPath), "DXF", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var items = new List<PartItem>();
        try
        {
            foreach (var label in selected)
            {
                var group = drawing.Groups[label.GroupId!.Value - 1];
                string name = string.Concat(label.Name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                string path = Path.Combine(folder, $"{group.Id:D3}_{name[..Math.Min(80, name.Length)]}.dxf");
                EditablePartDxf.Write(group.Segments, group.Texts, group.Colors, path);
                var modes = group.Segments.Select(s => s.Layer).Concat(group.Texts.Select(t => t.Layer))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(s => s, s => CombinedDrawing.MarkLayer(s) ? LayerMode.Attach :
                        CombinedDrawing.CutLayer(s) ? LayerMode.Cut : LayerMode.NotCut, StringComparer.OrdinalIgnoreCase);
                var item = PartItem.ReadDxfForList(path, layerModes: modes);
                label.Parse(out double thickness, out int quantity);
                item.Name = label.Name.Trim();
                item.Quantity = quantity;
                item.RestoreMaterialThickness(label.Material.Trim(), thickness);
                AssignDxfPreset(item, settings, label.Material.Trim());
                items.Add(item);
            }
        }
        catch
        {
            Directory.Delete(folder, true);
            throw;
        }
        return items;
    }

    internal static bool FitsStock(PartItem part, SheetPreset preset, double margin, bool canRotate)
    {
        double width = preset.Width - 2 * margin, height = preset.Height - 2 * margin;
        return (part.Width <= width && part.Height <= height) ||
               (canRotate && part.Height <= width && part.Width <= height);
    }

    public int AddDxfFiles(IEnumerable<string> paths, ICollection<PartItem> parts, Func<string, PartItem?, string> uniqueName)
    {
        int added = 0;
        foreach (var file in DrawingFiles(paths).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var full = Path.GetFullPath(file);
            if (parts.Any(x => x.IsDxf && string.Equals(x.SourcePath, full, StringComparison.OrdinalIgnoreCase)))
                continue;

            var item = PartItem.ReadDxfForList(full);
            item.Name = uniqueName(item.Name, null);
            parts.Add(item);
            added++;
        }

        return added;
    }

    public PartItem AddRectangle(ICollection<PartItem> parts, Func<string, PartItem?, string> uniqueName)
    {
        var item = PartItem.NewRect(uniqueName("Chu_nhat", null), 200, 100);
        parts.Add(item);
        return item;
    }

    public int RemoveParts(ICollection<PartItem> parts, IEnumerable<PartItem> removeThese)
    {
        var removing = removeThese.Where(p => parts.Contains(p)).Distinct().ToArray();
        foreach (var part in removing) parts.Remove(part);
        return removing.Length;
    }

    public void ClearParts(ICollection<PartItem> parts)
    {
        parts.Clear();
    }

    public string UniqueName(IEnumerable<PartItem> parts, string name, PartItem? except)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "Chi_tiet";
        string candidate = name;
        for (int index = 2; parts.Any(p => p != except && string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)); index++)
            candidate = $"{name}_{index}";
        return candidate;
    }
}
