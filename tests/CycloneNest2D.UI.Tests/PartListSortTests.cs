using System.ComponentModel;
using CycloneNest2D.Core;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class PartListSortTests
{
    [Theory]
    [InlineData(PartFilterField.Name, true)]
    [InlineData(PartFilterField.MaterialThicknessLabel, false)]
    [InlineData(PartFilterField.Width, false)]
    [InlineData(PartFilterField.Height, true)]
    [InlineData(PartFilterField.Quantity, true)]
    [InlineData(PartFilterField.Priority, false)]
    [InlineData(PartFilterField.Flip, true)]
    [InlineData(PartFilterField.Info, true)]
    public void EveryColumnSupportsBothDirections(PartFilterField field, bool firstComesBeforeSecond)
    {
        var first = PartItem.NewRect("LV5_T2", 110, 9.75, 2);
        var second = PartItem.NewTemplate("LV5_T10", StandardPartShape.Rectangle, 15.5, 100, qty: 10);
        first.RestoreMaterialThickness("ZAM", 10);
        second.RestoreMaterialThickness("ZAM", 2.5);
        first.Priority = 5;
        second.Priority = 1;
        second.Flip = true;
        first.SetSequence(1);
        second.SetSequence(2);
        var ascending = new PartListSort(field, ListSortDirection.Ascending);
        var descending = new PartListSort(field, ListSortDirection.Descending);
        var expected = firstComesBeforeSecond ? new[] { first, second } : new[] { second, first };

        Assert.Equal(expected, new[] { second, first }.Order(ascending));
        Assert.Equal(expected.Reverse(), new[] { first, second }.Order(descending));
    }

    [Theory]
    [InlineData(ListSortDirection.Ascending)]
    [InlineData(ListSortDirection.Descending)]
    public void EqualValuesKeepSequenceInBothDirections(ListSortDirection direction)
    {
        var first = PartItem.NewRect("T2", 12, 30);
        var last = PartItem.NewRect("T2", 12, 30);
        first.SetSequence(3);
        last.SetSequence(7);
        foreach (var field in Enum.GetValues<PartFilterField>())
        {
            var comparer = new PartListSort(field, direction);
            Assert.Equal(new[] { first, last }, new[] { last, first }.Order(comparer));
            Assert.Equal(0, comparer.Compare(first, first));
        }
    }

    [Fact]
    public void FiltersAndSortingPreserveProjectOrderAndNestingPriorities()
    {
        var vm = new MainViewModel(new FakeDialogs());
        var first = PartItem.NewRect("LV5_T20", 40, 20);
        var hidden = PartItem.NewRect("OTHER", 11, 22);
        var third = PartItem.NewRect("LV5_T10", 110, 30);
        var fourth = PartItem.NewRect("LV5_T2", 11, 22);
        first.Priority = 5;
        third.Priority = 2;
        fourth.Priority = 1;
        first.RestoreMaterialThickness("ZAM", 1);
        third.RestoreMaterialThickness("SS400", 3);
        fourth.RestoreMaterialThickness("SS400", 2);
        var original = new[] { first, hidden, third, fourth };
        foreach (var part in original) vm.Parts.Add(part);
        var filter = new PartListFilter { Search = "LV5" };
        var byMaterial = new PartListSort(PartFilterField.MaterialThicknessLabel, ListSortDirection.Ascending);
        var view = vm.Parts.Where(filter.Matches).Order(byMaterial);
        Assert.Equal(new[] { fourth, third, first }, view);
        third.Thickness = 1.5;
        Assert.Equal(new[] { third, fourth, first }, view);
        Assert.Equal(original, vm.Parts);
        Assert.Equal(new[] { 1, 2, 3, 4 }, vm.Parts.Select(p => p.Sequence));
        Assert.Equal(new[] { 5, 3, 2, 1 }, vm.Parts.Select(p => p.ToDefinition().Priority));
    }

    [Fact]
    public void QuantityUsesTotalEvenAfterPlacement()
    {
        var vm = new MainViewModel(new FakeDialogs());
        var small = PartItem.NewRect("Small", 30, 30, 2);
        var large = PartItem.NewRect("Large", 30, 30, 10);
        vm.Parts.Add(large);
        vm.Parts.Add(small);
        Assert.True(vm.TryPlaceManually(small, 50, 50));
        Assert.Equal("1/2", small.QuantityProgress);
        Assert.Equal("0/10", large.QuantityProgress);
        Assert.Equal(new[] { small, large }, vm.Parts.Order(
            new PartListSort(PartFilterField.Quantity, ListSortDirection.Ascending)));
    }
}
