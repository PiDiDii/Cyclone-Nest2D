using System.Text.Json;
using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed record DxfRescanResult(int CheckedFiles, int UnchangedFiles, int UpdatedRows, int SkippedRows,
    IReadOnlyList<string> Problems);

internal static class DxfRescanService
{
    internal sealed record SourceRow(string Name, string Path, string? Hash, IReadOnlyDictionary<string, LayerMode> Layers,
        PartItem? ActivePart = null, ProjectStore.PartDto? SavedPart = null);

    internal sealed record SavedGroup(ProjectGroupItem Group, string Path, ProjectStore.ProjectDto Workspace, string Original,
        List<SourceRow> Rows);

    internal sealed record PreparedRow(SourceRow Row, PartItem Part);
    internal sealed record Scan(int Checked, int Unchanged, List<PreparedRow> Updates, List<SavedGroup> Groups, List<string> Problems);

    internal static Scan Prepare(IReadOnlyList<SourceRow> activeRows,
        IReadOnlyList<(ProjectGroupItem Group, string Name, string Path)> inactiveGroups, IProgress<string>? progress)
    {
        var problems = new List<string>();
        var groups = new List<SavedGroup>();
        var rows = activeRows.ToList();
        foreach (var (group, name, path) in inactiveGroups)
        {
            try
            {
                var (workspace, original) = ProjectStore.ReadWorkspaceForRescan(path);
                var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
                var sources = workspace.Parts.Where(part => part.Kind == nameof(PartKind.Dxf) && !string.IsNullOrWhiteSpace(part.Path))
                    .Select(part => new SourceRow(part.Name, Path.GetFullPath(Path.Combine(directory, part.Path!)),
                        part.SourceHash,
                        new Dictionary<string, LayerMode>(part.LayerModes ??
                            (part.Layers ?? []).Distinct(StringComparer.OrdinalIgnoreCase)
                                .ToDictionary(layer => layer, _ => LayerMode.Cut, StringComparer.OrdinalIgnoreCase),
                            StringComparer.OrdinalIgnoreCase), SavedPart: part)).ToList();
                groups.Add(new SavedGroup(group, path, workspace, original, sources));
                rows.AddRange(sources);
            }
            catch (Exception ex) when (IsWorkspaceError(ex))
            {
                problems.Add($"Nhóm {name}: {ex.Message}");
            }
        }

        var files = rows.GroupBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var updates = new List<PreparedRow>();
        int unchanged = 0;
        for (int i = 0; i < files.Length; i++)
        {
            var file = files[i];
            progress?.Report($"Đang quét lại nguồn · {i + 1}/{files.Length}");
            try
            {
                string hash = PartItem.ReadSourceHash(file.Key);
                var changed = file.Where(row => !string.Equals(row.Hash, hash, StringComparison.Ordinal)).ToArray();
                if (changed.Length == 0) { unchanged++; continue; }
                var raw = DxfReader.ReadRaw(file.Key);
                if (!string.Equals(hash, raw.SourceHash, StringComparison.Ordinal))
                {
                    problems.Add($"{file.Key}: file thay đổi trong khi đọc. Hãy quét lại.");
                    continue;
                }
                foreach (var row in changed)
                {
                    PartItem prepared = PartItem.PrepareDxfRescan(file.Key, raw, row.Layers);
                    if (prepared.Error is { } error)
                        problems.Add($"{row.Name}: {error}");
                    foreach (string warning in prepared.Warnings)
                        problems.Add($"{row.Name}: {warning}");
                    updates.Add(new PreparedRow(row, prepared));
                }
            }
            catch (Exception ex) when (PartItem.IsDxfReadError(ex))
            {
                problems.Add($"{file.Key}: {ex.Message}");
            }
        }
        return new Scan(files.Length, unchanged, updates, groups, problems);
    }

    internal static bool IsWorkspaceError(Exception ex) =>
        PartItem.IsDxfReadError(ex) || ex is JsonException or ArgumentException;

    internal static void ApplySavedRows(ProjectStore.ProjectDto workspace, IReadOnlyList<PreparedRow> rows)
    {
        foreach (var (row, part) in rows)
        {
            if (row.SavedPart is not { } saved) continue;
            saved.SourceHash = part.SourceHash;
            saved.LayerModes = part.Layers.ToDictionary(layer => layer.Name, layer => layer.Mode, StringComparer.OrdinalIgnoreCase);
        }
        if (workspace.Result is not { } result) return;
        var names = rows.Select(change => change.Row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in result.Sheets)
        {
            if (sheet.Placements.RemoveAll(placement => names.Contains(placement.PartName)) == 0) continue;
            sheet.IsModified = true;
            workspace.IsEdited = true;
        }
        var placed = result.Sheets.SelectMany(sheet => sheet.Placements)
            .GroupBy(placement => placement.PartName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        result.Unplaced.Clear();
        foreach (var part in workspace.Parts)
        {
            int remaining = part.Quantity - placed.GetValueOrDefault(part.Name);
            if (remaining > 0) result.Unplaced.Add($"{part.Name}: còn {remaining} / {part.Quantity} chi tiết chưa xếp.");
        }
    }
}
