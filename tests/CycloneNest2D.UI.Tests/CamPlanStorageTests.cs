using System.Text.Json;
using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

[Trait("Category", "ProjectMigration")]
public sealed class CamPlanStorageTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("n2d-cam-");
    private string Workspace => Path.Combine(_folder.FullName, "group.nest2d");
    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void SavingAndCopyingWorkspaceRetainsOrderDirectionAndStartFractions()
    {
        var result = new NestResult();
        var sheet = new SheetResult { Index = 1, Width = 300, Height = 200 };
        sheet.Placements.Add(new Placement("A", 1, 10, 20, 32, 48, false));
        result.Sheets.Add(sheet);
        var plan = new CamPlan("layout", [
            new CamPathEdit("mark", 1, true),
            new CamPathEdit("hole-2", 0.125, false),
            new CamPathEdit("hole-1", 0, false),
            new CamPathEdit("outer", 0.875, true)
        ]);
        var group = new ProjectGroupItem("g", "Group", Workspace);
        new ProjectLifecycleService().SaveActiveWorkspace(group, new NestSettings(),
            [PartItem.NewRect("A", 32, 48)], result, new SheetDefinition(300, 200, 5, 1),
            false, false, TimeSpan.FromSeconds(3), null, [plan]);
        string copy = Path.Combine(_folder.FullName, "copy", "group.nest2d");
        ProjectStore.CopyWorkspace(Workspace, copy);

        foreach (string path in new[] { Workspace, copy })
        {
            var problems = new List<string>();
            var saved = ProjectStore.LoadWorkspace(path, new NestSettings(), problems);
            Assert.Empty(problems);
            var restored = Assert.Single(saved.CamPlans);
            Assert.Equal(plan.LayoutKey, restored.LayoutKey);
            Assert.Equal(plan.Paths.ToArray(), restored.Paths.ToArray());
            var restoredSheet = Assert.Single(Assert.IsType<NestResult>(saved.Result).Sheets);
            Assert.Equal(sheet.Placements, restoredSheet.Placements);
            Assert.False(restoredSheet.IsModified);
            Assert.False(saved.IsEdited);
            Assert.False(saved.IsStale);
            Assert.Equal(TimeSpan.FromSeconds(3), saved.LastNestDuration);
        }
    }

    [Fact]
    public void VersionElevenRejectsDamagedTechnologyPerLayout()
    {
        File.WriteAllText(Workspace, """
            {"Version":11,"Kind":"CycloneNest2D.Group","Parts":[],
            "CamPlans":[
               {"LayoutKey":"valid","Paths":[{"Id":"a","Start":0.1,"Reversed":true,"Joints":[{"Fraction":0.5,"Width":0.2}]}]},
               {"LayoutKey":"broken","Paths":[{"Id":"a","Start":0,"Reversed":false,"Joints":[null]}]},
               {"LayoutKey":"lead","Paths":[{"Id":"a","Start":0,"Reversed":false,"LeadOut":{"Kind":3,"Length":1,"Angle":45,"Radius":0}}]},
               {"LayoutKey":"invalid","Paths":[{"Id":"a","Start":0,"Reversed":false,"Joints":[{"Fraction":0.25,"Width":-1}]}]},
               {"LayoutKey":"conflict","Kerf":0.2,"SharedEdges":["x"],"Paths":[{"Id":"a","Start":0,"Reversed":false}]},
               {"LayoutKey":"duplicate","SharedEdges":["x","x"],"Paths":[{"Id":"a","Start":0,"Reversed":false}]}
            ]}
            """);
        var problems = new List<string>();
        var saved = ProjectStore.LoadWorkspace(Workspace, new NestSettings(), problems);
        var restored = Assert.Single(saved.CamPlans);
        Assert.Equal("valid", restored.LayoutKey);
        var path = Assert.Single(restored.Paths);
        Assert.Equal(new CamJoint(.5, .2), Assert.Single(path.Joints!));
        Assert.False(path.OrderLocked);
        Assert.False(path.StartLocked);
        Assert.Contains("5 kế hoạch", Assert.Single(problems));
    }

    [Fact]
    public void VersionNineHasNoEditsAndRetainsPriorityWhenUpgraded()
    {
        File.WriteAllText(Workspace, """
            {"Version":9,"Kind":"CycloneNest2D.Group",
             "Parts":[{"Kind":"Rect","Name":"A","Width":32,"Height":48,"Priority":5}]}
            """);
        var problems = new List<string>();
        var settings = new NestSettings();
        var loaded = ProjectStore.LoadWorkspace(Workspace, settings, problems);
        Assert.Empty(problems);
        Assert.Empty(loaded.CamPlans);
        Assert.Equal(5, Assert.Single(loaded.Parts).Priority);
        ProjectStore.Save(Workspace, settings, loaded.Parts);
        using var json = JsonDocument.Parse(File.ReadAllText(Workspace));
        Assert.Equal(ProjectStore.CurrentFormatVersion, json.RootElement.GetProperty("Version").GetInt32());
        Assert.False(json.RootElement.TryGetProperty("CamPlans", out _));
    }

    [Fact]
    public void FutureSchemaCannotBeLoadedOrCopied()
    {
        File.WriteAllText(Workspace, $$"""
            {"Version":{{ProjectStore.CurrentFormatVersion + 1}},"Kind":"CycloneNest2D.Group","CamPlans":[]}
            """);
        string copy = Path.Combine(_folder.FullName, "copy.nest2d");
        Assert.Throws<InvalidDataException>(() => ProjectStore.LoadWorkspace(Workspace, new NestSettings(), []));
        Assert.Throws<InvalidDataException>(() => ProjectStore.CopyWorkspace(Workspace, copy));
        Assert.False(File.Exists(copy));
    }

    [Fact]
    public void InvalidPlansAreSkippedAsAUnitAndOtherLayoutsStillLoad()
    {
        File.WriteAllText(Workspace, """
            {"Version":10,"Kind":"CycloneNest2D.Group",
             "Parts":[{"Kind":"Rect","Name":"A","Width":32,"Height":48}],
             "Result":{"Sheets":[{"Width":300,"Height":200,
               "Placements":[{"PartName":"A","Instance":1,"X":10,"Y":20,"Width":32,"Height":48}]}]},
             "CamPlans":[
               {"LayoutKey":"ok","Paths":[{"Id":"cut","Start":0.75,"Reversed":true}]},
               {"LayoutKey":"dup","Paths":[{"Id":"a","Start":0,"Reversed":true}]},
               {"LayoutKey":"dup","Paths":[{"Id":"a","Start":0.5,"Reversed":false}]},
               {"LayoutKey":"bad-order","Paths":[{"Id":"a","Start":0,"Reversed":false},{"Id":"a","Start":1,"Reversed":true}]},
               {"LayoutKey":"fraction","Paths":[{"Id":"a","Start":0,"Reversed":false},{"Id":"b","Start":1.1,"Reversed":true}]},
               {"LayoutKey":"overflow","Paths":[{"Id":"a","Start":1e309,"Reversed":false}]},
               {"LayoutKey":"ambiguous","Paths":[{"Id":"a","Start":0,"Start":1,"Reversed":false}]},
               {"LayoutKey":"wrong-type","Paths":[{"Id":"a","Start":false,"Reversed":true}]},
               {"LayoutKey":"missing","Paths":[{"Id":"a","Start":0}]},
               {"LayoutKey":"empty","Paths":[]},
               {"LayoutKey":"null","Paths":[null]},
               null
             ]}
            """);
        var problems = new List<string>();
        var snapshot = ProjectStore.LoadWorkspace(Workspace, new NestSettings(), problems);
        var saved = Assert.Single(snapshot.CamPlans);
        Assert.Equal("ok", saved.LayoutKey);
        Assert.Equal(new CamPathEdit("cut", 0.75, true), Assert.Single(saved.Paths));
        var sheet = Assert.Single(Assert.IsType<NestResult>(snapshot.Result).Sheets);
        Assert.Equal(new Placement("A", 1, 10, 20, 32, 48, false), Assert.Single(sheet.Placements));
        Assert.False(snapshot.IsStale);
        Assert.Contains("Gia công", Assert.Single(problems));
    }

    [Fact]
    public void MalformedCollectionReportsProblemAndStillLoadsParts()
    {
        File.WriteAllText(Workspace, """
            {"Version":10,"Parts":[{"Kind":"Rect","Name":"A","Width":32,"Height":48}],"CamPlans":{}}
            """);
        var problems = new List<string>();
        var snapshot = ProjectStore.LoadWorkspace(Workspace, new NestSettings(), problems);
        Assert.Empty(snapshot.CamPlans);
        Assert.Equal("A", Assert.Single(snapshot.Parts).Name);
        Assert.Contains("Gia công", Assert.Single(problems));
    }

    [Fact]
    public void InvalidEditCannotOverwriteExistingWorkspace()
    {
        var settings = new NestSettings();
        ProjectStore.Save(Workspace, settings, [PartItem.NewRect("A", 32, 48)]);
        var original = File.ReadAllBytes(Workspace);
        var valid = new CamPlan("layout", [new CamPathEdit("edge", 0.5, false)]);
        void Save(params CamPlan[] plans) =>
            ProjectStore.SaveWorkspace(Workspace, settings, [], null, null, false, false,
                TimeSpan.Zero, null, camPlans: plans);
        Assert.Throws<InvalidDataException>(() => Save(valid, valid));
        Assert.Throws<InvalidDataException>(() => Save(new CamPlan("layout", [new CamPathEdit("a", double.NaN, true)])));
        Assert.Equal(original, File.ReadAllBytes(Workspace));
    }
}
