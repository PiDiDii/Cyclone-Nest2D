using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class ProjectHistoryTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"n2d-history-{Guid.NewGuid():N}")).FullName;

    [Fact]
    public void ProjectHistoryPersistsAndReopeningMovesTheProjectToTheTop()
    {
        string path = Path.Combine(_folder, "history.json");
        var history = ProjectHistory.Load(path);
        Assert.Empty(history.Projects);

        string first = Path.Combine(_folder, "first.nest2d");
        string second = Path.Combine(_folder, "second.nest2d");
        history.Track(first);
        history.Track(second);
        history.Track(first);

        var reopened = ProjectHistory.Load(path);
        Assert.Equal(new[] { first, second }, reopened.Projects.Select(project => project.Path));
    }

    [Fact]
    public void SuccessfulSaveAndOpenAreTrackedAndMissingProjectLeavesCurrentProjectOpen()
    {
        string first = Path.Combine(_folder, "first.nest2d");
        string second = Path.Combine(_folder, "second.nest2d");
        var dialogs = new FakeDialogs { SaveFile = first };
        var vm = new MainViewModel(dialogs);
        Assert.True(vm.SaveProject(false));
        Assert.Equal(first, Assert.Single(vm.RecentProjects).Path);

        vm.NewProject();
        dialogs.SaveFile = second;
        Assert.True(vm.SaveProject(false));
        vm.OpenRecentProjectCommand.Execute(vm.RecentProjects[1]);
        Assert.Equal(first, vm.ProjectPath);
        Assert.Equal(first, vm.RecentProjects[0].Path);

        Assert.False(vm.OpenProject(Path.Combine(_folder, "other.nest2d")));
        Assert.Equal(2, vm.RecentProjects.Count);
        File.Delete(second);
        vm.OpenRecentProjectCommand.Execute(vm.RecentProjects[1]);
        Assert.Equal(first, vm.ProjectPath);
        Assert.Contains("Không tìm thấy dự án", dialogs.Messages[^1]);
    }

    [Fact]
    public void CreateProjectUsesTheChosenNameAndFolderAndCanBeReopened()
    {
        var dialogs = new FakeDialogs { ProjectNameToCreate = "  Ca tháng 11  ", Folder = _folder };
        var vm = new MainViewModel(dialogs);
        Assert.True(vm.CreateNewProjectFromDialog());

        string project = Path.Combine(_folder, "Ca tháng 11.nest2d");
        Assert.Equal(project, vm.ProjectPath);
        Assert.Equal(project, Assert.Single(vm.RecentProjects).Path);
        Assert.False(vm.IsProjectDirty);
        Assert.True(File.Exists(Assert.Single(vm.ProjectGroups).Path));
        Assert.True(new MainViewModel(new FakeDialogs()).OpenProject(project));
    }

    [Fact]
    public void StartupProjectDialogsRequireASuccessfulOpenOrCreate()
    {
        var dialogs = new FakeDialogs();
        var vm = new MainViewModel(dialogs);
        Assert.False(vm.OpenProjectDialog());
        Assert.False(vm.CreateNewProjectFromDialog());
        Assert.Null(vm.ProjectPath);

        dialogs.OpenFile = Path.Combine(_folder, "invalid.nest2d");
        File.WriteAllText(dialogs.OpenFile, "invalid project");
        Assert.False(vm.OpenProjectDialog());
        Assert.Null(vm.ProjectPath);
        Assert.Contains("Không mở được dự án", Assert.Single(dialogs.Messages));

        dialogs.Folder = _folder;
        dialogs.ProjectNameToCreate = "Startup";
        Assert.True(vm.CreateNewProjectFromDialog());
        dialogs.OpenFile = vm.ProjectPath;

        var reopened = new MainViewModel(dialogs);
        Assert.True(reopened.OpenProjectDialog());
        Assert.Equal(vm.ProjectPath, reopened.ProjectPath);
    }

    [Fact]
    public void CancellingOrChoosingAnExistingNameKeepsTheOpenProjectAndItsChanges()
    {
        string existing = Path.Combine(_folder, "Existing.nest2d");
        var dialogs = new FakeDialogs { ProjectNameToCreate = "Existing", Folder = _folder };
        var vm = new MainViewModel(dialogs);
        vm.NewProjectCommand.Execute(null);
        string savedContents = File.ReadAllText(existing);
        vm.AddRect();

        dialogs.Folder = null;
        dialogs.ProjectNameToCreate = "Cancelled";
        vm.NewProjectCommand.Execute(null);
        Assert.Empty(dialogs.Confirmations);

        dialogs.Folder = _folder;
        dialogs.ProjectNameToCreate = "Existing";
        vm.NewProjectCommand.Execute(null);

        Assert.Equal(existing, vm.ProjectPath);
        Assert.True(vm.IsProjectDirty);
        Assert.Single(vm.Parts);
        Assert.Equal(savedContents, File.ReadAllText(existing));
        Assert.Single(Directory.GetFiles(ProjectStore.DataDirectory(existing)));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
