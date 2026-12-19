using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class PartListFilterTests
{
    private static PartFilterRule Values(params string[] selected) =>
        new(Values: selected.ToHashSet(StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void SearchAndColumnFiltersIntersectWithoutChangingSourceOrSequence()
    {
        var first = PartItem.NewRect("LV5_T48", 100.004, 200);
        var second = PartItem.NewRect("LV5_T49", 100, 200);
        var third = PartItem.NewRect("CAP5_T48", 105, 210);
        first.RestoreMaterialThickness("ZAM", 1.5);
        second.RestoreMaterialThickness("SS400", 2);
        third.RestoreMaterialThickness("SS400", 1.5);
        var parts = new[] { first, second, third };
        var filter = new PartListFilter { Search = "lv5" };
        filter[PartFilterField.MaterialThicknessLabel] = Values(first.MaterialThicknessLabel, second.MaterialThicknessLabel);
        filter[PartFilterField.Width] = new(Min: 100, Max: 100);
        filter[PartFilterField.Height] = new(Max: 200);
        Assert.Equal(new[] { first, second }, parts.Where(filter.Matches));
        filter[PartFilterField.Name] = new("t48");
        Assert.Same(first, Assert.Single(parts, filter.Matches));
        filter.Search = "zam";
        Assert.True(filter.Matches(first));
        filter.Search = "CHỮ NHẬT";
        Assert.True(filter.Matches(first));
        filter[PartFilterField.MaterialThicknessLabel] = Values(second.MaterialThicknessLabel);
        Assert.DoesNotContain(parts, filter.Matches);
        filter[PartFilterField.MaterialThicknessLabel] = new();
        Assert.True(filter.Matches(first));
        filter.Clear();
        Assert.False(filter.Active);
        Assert.Equal(new[] { first, second, third }, parts.Where(filter.Matches));
        Assert.Equal(100.004, first.Width);
    }

    [Theory]
    [InlineData("1,5", " 2.25 ", 1.5, 2.25)]
    [InlineData("", "50,2", null, 50.2)]
    [InlineData("500", "", 500.0, null)]
    [InlineData("", "", null, null)]
    public void RangesAcceptBothDecimalSeparatorsAndOpenBounds(string from, string to, double? min, double? max)
    {
        Assert.True(PartFilterRule.TryRange(from, to, out var rule));
        Assert.Equal(min, rule.Min);
        Assert.Equal(max, rule.Max);
        Assert.Equal(min != null || max != null, rule.Active);
    }

    [Theory]
    [InlineData("-1", "5")]
    [InlineData("2,1", "2")]
    [InlineData("1,2.3", "5")]
    [InlineData("NaN", "")]
    [InlineData("", "Infinity")]
    public void InvalidOrReversedBoundsAreRejected(string from, string to)
    {
        Assert.False(PartFilterRule.TryRange(from, to, out var rule));
        Assert.False(rule.Active);
    }

    [Fact]
    public void RechecksFlipPriorityDimensionsAndErrorsAfterEdits()
    {
        var part = PartItem.NewRect("Rect", 0, 10);
        var filter = new PartListFilter();
        filter[PartFilterField.Info] = new("nhập tay", ErrorsOnly: true);
        Assert.True(filter.Matches(part));
        part.Width = 10;
        Assert.False(filter.Matches(part));
        filter[PartFilterField.Info] = new();
        filter[PartFilterField.Flip] = Values(PartListFilter.Flipped);
        filter[PartFilterField.Priority] = Values("4", "5");
        Assert.False(filter.Matches(part));
        part.Flip = true;
        Assert.False(filter.Matches(part));
        part.Priority = 4;
        Assert.True(filter.Matches(part));
        part.Priority = 5;
        Assert.True(filter.Matches(part));
        part.Flip = false;
        Assert.False(filter.Matches(part));
        Assert.Equal(new[] { 5, 4, 3, 2, 1 }, PriorityOption.Choices.Select(choice => choice.Level));
    }

    [Fact]
    public async Task NestAndDeleteOperateOnVisiblePartsAndQuantityFilterFollowsProgress()
    {
        var settings = new NestSettings { Margin = 0, Spacing = 0, SearchMode = NestSearchMode.Fast };
        settings.SheetPresets.Clear();
        var preset = new SheetPreset("Steel", 100, 100, "SS400", 2);
        settings.SheetPresets.Add(preset);
        var vm = new MainViewModel(new FakeDialogs(), settings);
        var shown = PartItem.NewRect("LV5", 20, 20, 2);
        var hidden = PartItem.NewRect("CAP", 25, 25);
        shown.AssignPreset(preset);
        hidden.AssignPreset(preset);
        vm.Parts.Add(shown);
        vm.Parts.Add(hidden);
        var filter = new PartListFilter { Search = "LV" };
        filter[PartFilterField.Quantity] = Values(PartListFilter.Pending);
        Assert.Same(shown, Assert.Single(vm.Parts, filter.Matches));
        Assert.True(vm.TryPlaceManually(shown, 50, 50));
        Assert.DoesNotContain(vm.Parts, filter.Matches);
        filter[PartFilterField.Quantity] = Values(PartListFilter.Partial);
        await vm.RunSelectedAsync(vm.Parts.Where(filter.Matches), () => true);
        Assert.DoesNotContain(vm.Parts, filter.Matches);
        filter[PartFilterField.Quantity] = Values(PartListFilter.Complete);
        Assert.Same(shown, Assert.Single(vm.Parts, filter.Matches));
        Assert.Equal(2, shown.PlacedQuantity);
        Assert.Equal(0, hidden.PlacedQuantity);
        Assert.Equal(1, vm.RemoveParts(vm.Parts.Where(filter.Matches), _ => true));
        Assert.Same(hidden, Assert.Single(vm.Parts));
    }
}
