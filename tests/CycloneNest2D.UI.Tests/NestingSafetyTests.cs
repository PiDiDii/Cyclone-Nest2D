using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class NestingSafetyTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"n2d-safety-{Guid.NewGuid():N}")).FullName;

    [Theory]
    [InlineData(NestSearchMode.Fast)]
    [InlineData(NestSearchMode.Balanced)]
    [InlineData(NestSearchMode.Quality)]
    public async Task AutoNestCountsExistingSheetsAgainstEachMaterialLimit(NestSearchMode mode)
    {
        var settings = new NestSettings
        {
            SheetWidth = 100, SheetHeight = 100, Margin = 0, Spacing = 0,
            SearchMode = mode, MaxSheetsPerMaterial = 1, TargetUtilizationPercent = 0
        };
        settings.SheetPresets.Clear();
        var steel = new SheetPreset("Steel", 100, 100, "SS400", 2);
        var zinc = new SheetPreset("Zinc", 100, 100, "ZAM", 2);
        settings.SheetPresets.Add(steel);
        settings.SheetPresets.Add(steel with { Name = "Steel long", Width = 120 });
        settings.SheetPresets.Add(zinc);
        var vm = new MainViewModel(new FakeDialogs(), settings);
        var first = PartItem.NewRect("First", 90, 90, 2, false);
        var second = PartItem.NewRect("Second", 90, 90, 2, false);
        first.AssignPreset(steel);
        second.AssignPreset(zinc);
        vm.Parts.Add(first);
        vm.Parts.Add(second);
        Assert.True(vm.TryPlaceManually(first, 50, 50));

        await vm.RunSelectedAsync([first, second], () => true);

        Assert.Equal(2, vm.Sheets.Count);
        Assert.Equal(1, first.PlacedQuantity);
        Assert.Equal(1, second.PlacedQuantity);
        Assert.Equal(2, vm.Messages.Count(message => message.Contains("đạt giới hạn số tấm", StringComparison.Ordinal)));
        Assert.Empty(vm.GetExportValidationErrors());
        var reloaded = new NestSettings();
        reloaded.FromJson(settings.ToJson());
        Assert.Equal(1, reloaded.MaxSheetsPerMaterial);
    }

    [Fact]
    public async Task AutoNestPlacesOnePointFiveMillimeterPartsOnMatchingStock()
    {
        var settings = new NestSettings { Margin = 5, Spacing = 3, MaxSeconds = 3 };
        settings.SheetPresets.Clear();
        var stock = new SheetPreset("ZAM 1.5", 3000, 1219, "ZAM", 1.5);
        settings.SheetPresets.Add(stock);
        var vm = new MainViewModel(new FakeDialogs(), settings);
        var part = PartItem.NewRect("ZAM bracket", 400, 300, 2);
        part.AssignPreset(stock);
        vm.Parts.Add(part);

        await vm.RunSelectedAsync([part], () => true);

        Assert.Equal(2, part.PlacedQuantity);
        Assert.NotEmpty(vm.Sheets);
        Assert.All(vm.Sheets, sheet =>
        {
            Assert.Equal("ZAM", sheet.Material);
            Assert.Equal(1.5, sheet.Thickness);
            Assert.NotEmpty(sheet.Sheet.Placements);
        });
        Assert.DoesNotContain(vm.Messages, message => message.StartsWith("Chưa đặt được:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AppendingAutomaticNestingRemovesEmptyCarryOverSheetsAndKeepsPlacements()
    {
        var settings = new NestSettings
        {
            SheetWidth = 100, SheetHeight = 100, Margin = 0, Spacing = 0,
            SearchMode = NestSearchMode.Fast, MaxSeconds = 5
        };
        settings.SheetPresets.Clear();
        var stock = new SheetPreset("Steel", 100, 100, "SS400", 2);
        var otherStock = new SheetPreset("Zinc", 100, 100, "ZAM", 1.5);
        settings.SheetPresets.Add(stock);
        settings.SheetPresets.Add(otherStock);
        var vm = new MainViewModel(new FakeDialogs(), settings);
        var part = PartItem.NewRect("Bracket", 90, 90, 3, false);
        part.AssignPreset(stock);
        vm.Parts.Add(part);

        Assert.True(vm.TryPlaceManually(part, 50, 50));
        var existingSheet = Assert.Single(vm.Result!.Sheets);
        var existingPlacement = Assert.Single(existingSheet.Placements);
        Assert.True(vm.AddManualSheet());
        Assert.Empty(Assert.Single(vm.Result.Sheets.Skip(1)).Placements);
        Assert.True(vm.AddManualSheet(otherStock));
        var unrelatedEmptySheet = Assert.Single(vm.Result.Sheets.Skip(2));

        await vm.RunSelectedAsync([part], () => true);

        Assert.DoesNotContain(vm.Result!.Sheets, sheet =>
            sheet.Placements.Count == 0 && sheet.Material == stock.Material && sheet.Thickness == stock.Thickness);
        Assert.Contains(unrelatedEmptySheet, vm.Result.Sheets);
        Assert.Same(existingSheet, vm.Result.Sheets[0]);
        Assert.Equal(existingPlacement, Assert.Single(existingSheet.Placements));
        Assert.Equal(3, part.PlacedQuantity);
        Assert.Equal(3, vm.Result.Sheets.Sum(sheet => sheet.Placements.Count));
        Assert.Equal(vm.Result.Sheets.Count, vm.Sheets.Count);
        Assert.All(vm.SheetGroups.Where(group => group.Material == stock.Material).SelectMany(group => group.Patterns),
            pattern => Assert.All(pattern.Sheets, sheet => Assert.NotEmpty(sheet.Sheet.Placements)));
    }

    [Fact]
    public void ChangedNestingSettingsPreserveExistingSheetsAndTheirExportRulesAfterReopen()
    {
        var (vm, _, _) = CreateProject();
        Assert.Empty(vm.GetExportValidationErrors());
        var original = Assert.Single(vm.Sheets).Sheet;
        var originalPlacement = Assert.Single(original.Placements);

        vm.Settings.Margin = 38;
        vm.Settings.Spacing = 11;
        Assert.False(vm.IsStale);
        Assert.Same(original, Assert.Single(vm.Sheets).Sheet);
        Assert.Equal(5, vm.Scene.Margin);
        Assert.Equal(3, vm.Scene.Spacing);
        Assert.True(vm.AddManualSheet());
        Assert.Equal(38, vm.Scene.Margin);
        Assert.Equal(11, vm.Scene.Spacing);
        Assert.True(vm.DeleteSelectedSheet());
        Assert.True(vm.UndoNestingEdit());
        Assert.Equal(38, vm.DefinitionFor(vm.Sheets[1].Sheet).Margin);
        Assert.True(vm.RedoNestingEdit());
        Assert.Equal(originalPlacement, Assert.Single(Assert.Single(vm.Sheets).Sheet.Placements));
        Assert.Empty(vm.GetExportValidationErrors());
        Assert.Null(vm.GetDxfExportBlockReason());
        vm.ExportDxf();
        Assert.Single(Directory.GetFiles(_folder, "*.dxf"));

        Assert.True(vm.AddManualSheet());
        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(vm.ProjectPath!));
        Assert.False(reopened.IsStale);
        Assert.Equal(new[] { 5d, 38d }, reopened.Sheets.Select(item => reopened.DefinitionFor(item.Sheet).Margin));
        Assert.Equal(new[] { 3d, 11d }, reopened.Sheets.Select(item => reopened.DefinitionFor(item.Sheet).Spacing));
        Assert.Empty(reopened.GetExportValidationErrors());
    }

    [Fact]
    public void ManualSheetCommandOffersOnlyMatchingUsableStockForRemainingParts()
    {
        var (vm, spent, dialogs) = CreateProject();
        Assert.True(vm.DeleteSelectedSheet());
        var needed = PartItem.NewRect("Needed", 80, 20);
        var small = new SheetPreset("Too small", 60, 60, "ZAM", 1.5);
        var rotatedFit = new SheetPreset("Rotated fit", 40, 100, "ZAM", 1.5);
        var regularFit = new SheetPreset("Regular fit", 150, 100, "ZAM", 1.5);
        var wrongThickness = regularFit with { Thickness = 2 };
        var spentStock = regularFit with { Material = "SUS304" };
        foreach (var stock in new[] { small, rotatedFit, regularFit, wrongThickness, spentStock })
            vm.Presets.Add(stock);
        spent.AssignPreset(spentStock);
        Assert.True(vm.TryPlaceManually(spent, 50, 45));
        needed.AssignPreset(regularFit);
        vm.Parts.Add(needed);
        var previous = vm.SelectedSheet;

        vm.AddManualSheetCommand.Execute(null);
        Assert.Equal(new[] { rotatedFit, regularFit }, dialogs.ManualSheetChoices);
        Assert.Same(previous, Assert.Single(vm.Sheets));

        needed.CanRotate = false;
        dialogs.ManualSheetSelection = regularFit;
        vm.AddManualSheetCommand.Execute(null);
        Assert.Equal(regularFit, Assert.Single(dialogs.ManualSheetChoices));
        var added = vm.SelectedSheet!.Sheet;
        Assert.Equal((regularFit.Material, regularFit.Thickness, regularFit.Width, regularFit.Height),
            (added.Material, added.Thickness, added.Width, added.Height));
        Assert.Empty(added.Placements);
    }

    [Fact]
    public void EditingAssignedStockDoesNotRewriteMaterialOfPlacedParts()
    {
        var (vm, part, dialogs) = CreateProject();
        Assert.True(vm.DeleteSelectedSheet());
        var stock = new SheetPreset("Original stock", 150, 100, "SS400", 2);
        vm.AddSheetPreset(stock);
        part.AssignPreset(stock);
        Assert.True(vm.TryPlaceManually(part, 50, 45));
        var sheet = Assert.Single(vm.Sheets).Sheet;

        vm.EditSheetPreset(stock, stock with { Material = "ZAM", Width = 200 });

        Assert.Null(part.AssignedPreset);
        Assert.Equal("SS400", part.Material);
        Assert.Equal("SS400", sheet.Material);
        Assert.Equal(1, part.PlacedQuantity);
        Assert.Empty(dialogs.Confirmations);
        Assert.False(vm.IsStale);
        Assert.Empty(vm.GetExportValidationErrors());
    }

    [Fact]
    public async Task QuantityIncreaseAllowsAppendingAndReductionBelowPlacedCountIsRejected()
    {
        var (vm, part, dialogs) = CreateProject();
        var stock = new SheetPreset("Stock", 150, 100, "SS400", 2);
        vm.Settings.SheetPresets.Add(stock);
        Assert.True(vm.DeleteSelectedSheet());
        part.AssignPreset(stock);
        Assert.True(vm.TryPlaceManually(part, 50, 40));
        var original = Assert.Single(vm.Result!.Sheets);
        var firstPlacement = Assert.Single(original.Placements);

        part.Quantity = 3;
        Assert.False(vm.IsStale);
        Assert.Equal("1/3", part.QuantityProgress);
        part.Quantity = 0;
        Assert.Equal("1/3", part.QuantityProgress);
        Assert.Contains("lớn hơn hoặc bằng số đã xếp (1)", Assert.Single(dialogs.Messages));

        await vm.RunSelectedAsync(new[] { part }, () => false);
        Assert.Same(original, Assert.Single(vm.Result!.Sheets));
        Assert.Equal("1/3", part.QuantityProgress);

        await vm.RunSelectedAsync(new[] { part }, () =>
        {
            vm.Settings.Margin = 8;
            vm.Settings.Spacing = 7;
            vm.Settings.SearchMode = NestSearchMode.Fast;
            vm.Settings.Direction = NestDirection.FillLength;
            return true;
        });

        Assert.Equal("3/3", part.QuantityProgress);
        Assert.Same(original, vm.Result!.Sheets[0]);
        Assert.Equal(firstPlacement, Assert.Single(original.Placements));
        Assert.Equal(5, vm.DefinitionFor(original).Margin);
        Assert.All(vm.Result.Sheets.Skip(1), sheet =>
        {
            Assert.Equal(8, vm.DefinitionFor(sheet).Margin);
            Assert.Equal(7, vm.DefinitionFor(sheet).Spacing);
        });
        Assert.Equal(2, vm.Result.Sheets.Skip(1).Sum(sheet => sheet.Placements.Count));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangingPlacedPartAttributesRequiresConfirmationAndRemovesOnlyThatPart(bool flip)
    {
        var dialogs = new FakeDialogs();
        var settings = new NestSettings { SheetWidth = 150, SheetHeight = 100, Margin = 5, Spacing = 3 };
        settings.SheetPresets.Clear();
        var vm = new MainViewModel(dialogs, settings);
        var changed = PartItem.NewRect("Changed", 20, 20, 2);
        var kept = PartItem.NewRect("Kept", 20, 20, 2);
        vm.Parts.Add(changed);
        vm.Parts.Add(kept);
        Assert.True(vm.TryPlaceManually(changed, 35, 40));
        Assert.True(vm.TryPlaceManually(kept, 90, 40));
        Assert.True(vm.AddManualSheet());
        Assert.True(vm.TryPlaceManually(changed, 40, 40));
        Assert.True(vm.TryPlaceManually(kept, 95, 40));
        var sheets = vm.Result!.Sheets.ToArray();
        var original = sheets.Select(sheet => sheet.Placements.Single(placement => placement.PartName == kept.Name)).ToArray();
        var namesBefore = vm.SheetGroups.SelectMany(group => group.Patterns).Select(pattern => pattern.Name).ToArray();
        var newStock = new SheetPreset("New stock", 150, 100, "ZAM", 2);

        void Change()
        {
            if (flip) changed.Flip = true;
            else changed.AssignPreset(newStock);
        }

        dialogs.ConfirmAnswer = false;
        Change();
        Assert.Equal("2/2", changed.QuantityProgress);
        Assert.False(changed.Flip);
        Assert.Null(changed.AssignedPreset);
        Assert.Contains("2 bản", Assert.Single(dialogs.Confirmations));
        Assert.Contains("2 tấm", dialogs.Confirmations[0]);
        Assert.All(namesBefore, name => Assert.Contains(name, dialogs.Confirmations[0]));

        dialogs.ConfirmAnswer = true;
        Change();
        Assert.Equal("0/2", changed.QuantityProgress);
        Assert.Equal(flip, changed.Flip);
        Assert.Equal(flip ? null : newStock, changed.AssignedPreset);
        Assert.Equal(sheets, vm.Result.Sheets);
        Assert.Equal(original, sheets.Select(sheet => Assert.Single(sheet.Placements)));
        Assert.Equal("2/2", kept.QuantityProgress);
        Assert.False(vm.IsStale);
        Assert.All(sheets, sheet => Assert.True(sheet.IsModified));
        Assert.All(vm.SheetGroups.SelectMany(group => group.Patterns), pattern => Assert.True(pattern.HasModifiedSheets));
    }

    [Fact]
    public void DeletingPartRemovesItsPlacementsAndOnlyMarksAffectedSheets()
    {
        var (vm, removed, dialogs) = CreateProject();
        var kept = PartItem.NewRect("Kept", 20, 20, 2);
        vm.Parts.Add(kept);
        Assert.True(vm.TryPlaceManually(kept, 105, 45));
        Assert.True(vm.AddManualSheet());
        Assert.True(vm.TryPlaceManually(kept, 75, 55));
        var sheets = vm.Result!.Sheets.ToArray();
        foreach (var sheet in sheets) sheet.IsModified = false;
        var other = Assert.Single(sheets[1].Placements);
        string affected = vm.SheetGroups.SelectMany(group => group.Patterns).Single(pattern => pattern.Sheet == sheets[0]).Name;
        string unaffected = vm.SheetGroups.SelectMany(group => group.Patterns).Single(pattern => pattern.Sheet == sheets[1]).Name;

        dialogs.ConfirmAnswer = false;
        Assert.Equal(0, vm.RemoveParts(new[] { removed }));
        Assert.Equal(2, sheets[0].Placements.Count);
        Assert.Contains(affected, Assert.Single(dialogs.Confirmations));
        Assert.DoesNotContain(unaffected, dialogs.Confirmations[0]);

        dialogs.ConfirmAnswer = true;
        Assert.Equal(1, vm.RemoveParts(new[] { removed }));
        Assert.Same(kept, Assert.Single(vm.Parts));
        Assert.All(sheets, sheet => Assert.Equal(kept.Name, Assert.Single(sheet.Placements).PartName));
        Assert.Equal(other, Assert.Single(sheets[1].Placements));
        Assert.True(sheets[0].IsModified);
        Assert.False(sheets[1].IsModified);
        Assert.False(vm.IsStale);
        Assert.Empty(vm.GetExportValidationErrors());
        vm.ExportDxf();
        var batch = Assert.Single(Directory.GetDirectories(_folder, "Nest-*"));
        Assert.Equal(2, Directory.GetFiles(batch, "*.dxf").Length);
        Assert.Contains("đã chỉnh sửa", dialogs.Confirmations[^1]);
    }

    [Fact]
    public void ManualRotationMarksTheProjectUnsavedAndPersistsOnSave()
    {
        var (vm, _, dialogs) = CreateProject();
        Assert.True(vm.SaveProject(false));
        Assert.False(vm.IsProjectDirty);

        vm.SelectedPlacement = 0;
        vm.RotateSelected();
        Assert.True(vm.IsProjectDirty);
        Assert.True(vm.SaveProject(false));

        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(dialogs.SaveFile!));
        Assert.Equal(90, Assert.Single(reopened.SelectedSheet!.Sheet.Placements).AngleDeg);
    }

    [Fact]
    public void LockedPartRejectsManualRotationAndBlocksExportOfAnOlderRotatedPlacement()
    {
        var (vm, _, _) = CreateProject(canRotate: false);
        vm.SelectedPlacement = 0;
        var placements = vm.SelectedSheet!.Sheet.Placements;
        var original = Assert.Single(placements);

        vm.RotateSelectedAt(50, 45);
        Assert.Equal(original, Assert.Single(placements));
        Assert.Contains("khóa hướng", vm.Status);

        placements[0] = PlacementOps.Rotated90(original);
        Assert.Contains("dù khóa hướng", Assert.Single(vm.GetExportValidationErrors()));
        vm.ExportDxf();
        Assert.Empty(Directory.GetFiles(_folder, "*.dxf"));
    }

    [Fact]
    public void ExportReplacesAnExistingDxfOnlyAfterConfirmation()
    {
        var (vm, _, dialogs) = CreateProject();
        vm.ExportDxf();
        string path = Assert.Single(Directory.GetFiles(_folder, "*.dxf"));
        const string original = "Previous drawing";
        File.WriteAllText(path, original);

        dialogs.ConfirmAnswer = false;
        vm.ExportDxf();
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Equal(2, dialogs.Confirmations.Count);
        Assert.Contains("Ghi đè", dialogs.Confirmations[^1]);

        dialogs.ConfirmAnswer = true;
        vm.ExportDxf();
        Assert.Equal(4, dialogs.Confirmations.Count);
        Assert.NotEqual(original, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    [Fact]
    public void ModifiedSheetsWarnAtExportAndRemainMarkedAfterSaving()
    {
        var (vm, _, dialogs) = CreateProject();
        Assert.Null(vm.GetDxfExportBlockReason());

        vm.SelectedPlacement = 0;
        vm.RotateSelected();
        Assert.Null(vm.GetDxfExportBlockReason());
        dialogs.ConfirmAnswer = false;
        vm.ExportDxf();
        Assert.Empty(Directory.GetFiles(_folder, "*.dxf"));
        Assert.Contains(vm.SelectedNestingPattern!.Name, Assert.Single(dialogs.Confirmations));
        dialogs.ConfirmAnswer = true;
        vm.ExportDxf();
        Assert.Single(Directory.GetFiles(_folder, "*.dxf"));
        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(dialogs.SaveFile!));
        Assert.Null(reopened.GetDxfExportBlockReason());
        Assert.True(Assert.Single(reopened.Result!.Sheets).IsModified);
    }

    [Fact]
    public async Task SelectedNestingAppendsOnlyMissingQuantityAndPreservesPreviousSheets()
    {
        var settings = new NestSettings { MaxSeconds = 3, Margin = 5, Spacing = 3 };
        var preset = new SheetPreset("Stock", 200, 120, "SS400", 2.5);
        settings.SheetPresets.Add(preset);
        var vm = new MainViewModel(new FakeDialogs(), settings);
        var selected = PartItem.NewRect("Selected", 30, 20, 3);
        var other = PartItem.NewRect("Other", 25, 20, 1);
        selected.AssignPreset(preset);
        other.AssignPreset(preset);
        vm.Parts.Add(selected);
        vm.Parts.Add(other);
        Assert.True(vm.TryPlaceManually(selected, 50, 40));
        var previousSheet = Assert.Single(vm.Result!.Sheets);
        var originalPlacement = Assert.Single(previousSheet.Placements);
        Assert.Equal("1/3", selected.QuantityProgress);
        Assert.Equal("0/1", other.QuantityProgress);

        await vm.RunSelectedAsync(new[] { selected });

        Assert.Same(previousSheet, vm.Result!.Sheets[0]);
        Assert.Equal(originalPlacement, Assert.Single(previousSheet.Placements));
        Assert.Equal("3/3", selected.QuantityProgress);
        Assert.Equal("0/1", other.QuantityProgress);
        Assert.Equal(new[] { 1, 2, 3 }, vm.Result.Sheets.SelectMany(sheet => sheet.Placements).Select(placement => placement.Instance));
        Assert.True(previousSheet.IsModified);
        Assert.All(vm.Result.Sheets.Skip(1), sheet => Assert.False(sheet.IsModified));

        int previousCount = vm.Result.Sheets.Count;
        await vm.RunSelectedAsync(new[] { selected });
        Assert.Equal(previousCount, vm.Result.Sheets.Count);

        await vm.RunSelectedAsync(new[] { other });
        Assert.True(vm.Result.Sheets.Count > previousCount);
        Assert.Same(previousSheet, vm.Result.Sheets[0]);
        Assert.Equal("1/1", other.QuantityProgress);
        Assert.True(vm.DeleteSelectedSheet());
        Assert.Equal("0/1", other.QuantityProgress);
        Assert.Equal("3/3", selected.QuantityProgress);
    }

    [Fact]
    public async Task SelectedNestingWithoutSelectionLeavesTheExistingResultUntouched()
    {
        var (vm, _, dialogs) = CreateProject();
        var original = vm.Result;
        await vm.RunSelectedAsync(Array.Empty<PartItem>());
        Assert.Same(original, vm.Result);
        Assert.Empty(dialogs.Confirmations);
        Assert.Contains("Chọn ít nhất một dòng", Assert.Single(dialogs.Messages));
    }

    [Fact]
    public void FailedSaveAsKeepsTheOpenProjectAndItsGroupPaths()
    {
        var (vm, part, dialogs) = CreateProject();
        Assert.True(vm.SaveProject(false));
        string originalPath = vm.ProjectPath!;
        string originalGroupPath = Assert.Single(vm.ProjectGroups).Path;
        part.Quantity = 2;

        dialogs.SaveFile = Directory.CreateDirectory(Path.Combine(_folder, "blocked.nest2d")).FullName;
        Assert.False(vm.SaveProject(true));
        Assert.Equal(originalPath, vm.ProjectPath);
        Assert.Equal(originalGroupPath, Assert.Single(vm.ProjectGroups).Path);
        Assert.True(vm.IsProjectDirty);

        Assert.True(vm.SaveProject(false));
        var reopened = new MainViewModel(new FakeDialogs());
        Assert.True(reopened.OpenProject(originalPath));
        Assert.Equal(Assert.Single(vm.ProjectGroups).Path, Assert.Single(reopened.ProjectGroups).Path);
        Assert.Equal(2, Assert.Single(reopened.Parts).Quantity);
    }

    private (MainViewModel ViewModel, PartItem Part, FakeDialogs Dialogs) CreateProject(bool canRotate = true)
    {
        var dialogs = new FakeDialogs { Folder = _folder, SaveFile = Path.Combine(_folder, "original.nest2d") };
        var settings = new NestSettings { SheetWidth = 150, SheetHeight = 100, Margin = 5, Spacing = 3 };
        settings.SheetPresets.Clear();
        var vm = new MainViewModel(dialogs, settings);
        var part = PartItem.NewRect("Plate", 30, 20, canRotate: canRotate);
        vm.Parts.Add(part);
        Assert.True(vm.TryPlaceManually(part, 50, 45));
        return (vm, part, dialogs);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
