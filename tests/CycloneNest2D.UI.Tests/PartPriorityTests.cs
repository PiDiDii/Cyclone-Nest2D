using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class PartPriorityTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"n2d-priority-{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(NestSearchMode.Fast, 5, 1)]
    [InlineData(NestSearchMode.Balanced, 5, 1)]
    [InlineData(NestSearchMode.Quality, 5, 1)]
    [InlineData(NestSearchMode.Fast, 3, 3)]
    public async Task StockSelectionUsesPriorityBeforeQuantityWhenOnlyOneSheetIsAllowed(
        NestSearchMode mode, int largePriority, int smallPriority)
    {
        var settings = new NestSettings
        {
            SheetWidth = 100, SheetHeight = 100, Margin = 0, Spacing = 0,
            SearchMode = mode, MaxSheetsPerMaterial = 1, TargetUtilizationPercent = 0
        };
        var stock = new SheetPreset("Small", 100, 100, "SS400", 2);
        var wider = stock with { Name = "Wide", Width = 130 };
        settings.SheetPresets.Clear();
        settings.SheetPresets.Add(stock);
        settings.SheetPresets.Add(wider);
        var vm = new MainViewModel(new FakeDialogs(), settings);
        var small = PartItem.NewRect("Small part", 42, 42, 4, false);
        var large = PartItem.NewRect("Large part", 126, 95, 1, false);
        small.AssignPreset(stock);
        large.AssignPreset(wider);
        small.Priority = smallPriority;
        large.Priority = largePriority;
        vm.Parts.Add(small);
        vm.Parts.Add(large);

        await vm.RunSelectedAsync([small, large], () => true);

        bool preferLarge = largePriority > smallPriority;
        Assert.Equal(preferLarge ? wider.Width : stock.Width, Assert.Single(vm.Sheets).Sheet.Width);
        Assert.Equal(preferLarge ? 1 : 0, large.PlacedQuantity);
        Assert.Equal(preferLarge ? 0 : 4, small.PlacedQuantity);
        Assert.Empty(vm.GetExportValidationErrors());
    }

    [Fact]
    public async Task EditingPriorityKeepsPreviousPlacementAndAffectsOnlyTheNextRun()
    {
        var settings = new NestSettings
        {
            SheetWidth = 100, SheetHeight = 100, Margin = 0, Spacing = 0,
            MaxSheetsPerMaterial = 2, SearchMode = NestSearchMode.Fast
        };
        settings.SheetPresets.Clear();
        var stock = new SheetPreset("Steel", 100, 100, "SS400", 2);
        settings.SheetPresets.Add(stock);
        var dialogs = new FakeDialogs { Folder = _folder, SaveFile = Path.Combine(_folder, "priority.nest2d") };
        var vm = new MainViewModel(dialogs, settings);
        var normal = PartItem.NewRect("Normal", 95, 95);
        var urgent = PartItem.NewRect("Urgent", 80, 80, 2);
        normal.AssignPreset(stock);
        urgent.AssignPreset(stock);
        vm.Parts.Add(normal);
        vm.Parts.Add(urgent);
        Assert.True(vm.TryPlaceManually(urgent, 50, 50));
        var original = Assert.Single(Assert.Single(vm.Sheets).Sheet.Placements);
        Assert.True(vm.SaveProject(true));
        Assert.False(vm.IsProjectDirty);
        Assert.Equal(3, urgent.Priority);

        Assert.PropertyChanged(urgent, nameof(PartItem.Priority), () => urgent.Priority = 5);

        Assert.True(vm.IsProjectDirty);
        Assert.False(vm.IsStale);
        Assert.Equal(original, Assert.Single(Assert.Single(vm.Sheets).Sheet.Placements));
        Assert.Empty(vm.GetExportValidationErrors());
        await vm.RunSelectedAsync([normal, urgent], () => true);
        Assert.Equal(2, vm.Sheets.Count);
        Assert.Equal(original, Assert.Single(vm.Sheets[0].Sheet.Placements));
        Assert.Equal(2, urgent.PlacedQuantity);
        Assert.Equal(0, normal.PlacedQuantity);
        Assert.Empty(vm.GetExportValidationErrors());
    }

    [Fact]
    [Trait("Category", "ProjectMigration")]
    public void RoundTripRestoresPrioritiesForAllPartKindsAndTheirEngineDefinitions()
    {
        var path = Path.Combine(_folder, "parts.nest2d");
        var dxf = Path.Combine(_folder, "circle.dxf");
        File.WriteAllText(dxf, "0\nSECTION\n2\nENTITIES\n0\nCIRCLE\n8\n0\n10\n25\n20\n25\n40\n25\n0\nENDSEC\n0\nEOF\n");
        var rect = PartItem.NewRect("Rect", 10, 20);
        var template = PartItem.NewTemplate("Template", StandardPartShape.Circle, 30, 30);
        var imported = PartItem.FromDxf(dxf);
        rect.Priority = 1;
        template.Priority = 4;
        imported.Priority = 5;
        ProjectStore.Save(path, new NestSettings(), [rect, template, imported]);

        var problems = new List<string>();
        var parts = ProjectStore.LoadWorkspace(path, new NestSettings(), problems).Parts;
        Assert.Empty(problems);
        Assert.Equal(new[] { 1, 4, 5 }, parts.Select(p => p.Priority));
        Assert.Equal(new[] { 1, 4, 5 }, parts.Select(p => p.ToDefinition().Priority));
    }

    [Fact]
    [Trait("Category", "ProjectMigration")]
    public void LegacyWorkspaceGetsNeutralPriorityAndInvalidCurrentLevelIsRejected()
    {
        var path = Path.Combine(_folder, "legacy.nest2d");
        File.WriteAllText(path, """
            {"Version":8,"Parts":[{"Kind":"Rect","Name":"Legacy","Width":10,"Height":20}]}
            """);
        Assert.Equal(3, Assert.Single(ProjectStore.LoadWorkspace(path, new NestSettings(), []).Parts).Priority);

        File.WriteAllText(path, """
            {"Version":9,"Parts":[{"Kind":"Rect","Name":"Invalid","Width":10,"Height":20,"Priority":6}]}
            """);
        Assert.Throws<InvalidDataException>(() => ProjectStore.LoadWorkspace(path, new NestSettings(), []));
    }
}
