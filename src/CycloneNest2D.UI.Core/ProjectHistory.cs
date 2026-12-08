using System.Collections.ObjectModel;
using System.Text.Json;

namespace CycloneNest2D.UI;

public sealed record RecentProject(string Path, DateTimeOffset LastOpened)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string LastOpenedText => LastOpened.ToLocalTime().ToString("g");
}

public sealed class ProjectHistory
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly ObservableCollection<RecentProject> _projects = new();
    private readonly string? _path;

    private sealed record Entry(string Path, DateTimeOffset LastOpened);
    private sealed record State(List<Entry>? Projects);

    public ProjectHistory(string? path = null)
    {
        _path = path;
        Projects = new ReadOnlyObservableCollection<RecentProject>(_projects);
    }

    public static string DefaultFilePath => Path.Combine(
        Path.GetDirectoryName(NestSettings.DefaultFilePath)!, "project-history.json");

    public ReadOnlyObservableCollection<RecentProject> Projects { get; }

    public static ProjectHistory Load(string path)
    {
        var history = new ProjectHistory(path);
        if (!File.Exists(path)) return history;
        var state = JsonSerializer.Deserialize<State>(File.ReadAllText(path))
            ?? throw new InvalidDataException("File lịch sử dự án đang trống.");
        if (state.Projects != null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in state.Projects.Where(entry => entry != null).OrderByDescending(entry => entry.LastOpened))
            {
                if (string.IsNullOrWhiteSpace(entry.Path) || !Path.IsPathFullyQualified(entry.Path) || !seen.Add(entry.Path)) continue;
                history._projects.Add(new RecentProject(entry.Path, entry.LastOpened));
            }
        }
        return history;
    }

    public void Track(string path)
    {
        string fullPath = Path.GetFullPath(path);
        var existing = _projects.FirstOrDefault(project => string.Equals(project.Path, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing != null) _projects.Remove(existing);
        _projects.Insert(0, new RecentProject(fullPath, DateTimeOffset.UtcNow));
        Save();
    }

    public void Remove(RecentProject? project)
    {
        if (project == null) _projects.Clear();
        else _projects.Remove(project);
        Save();
    }

    private void Save()
    {
        if (_path == null) return;
        var entries = _projects.Select(project => new Entry(project.Path, project.LastOpened)).ToList();
        ProjectStore.WriteAtomically(_path, JsonSerializer.Serialize(new State(entries), Json));
    }
}
