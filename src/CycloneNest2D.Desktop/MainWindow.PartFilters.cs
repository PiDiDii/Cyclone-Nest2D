using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public sealed class PriorityTemplateSelector : DataTemplateSelector
{
    public DataTemplate Badge { get; set; } = null!;
    public DataTemplate Choice { get; set; } = null!;

    public override DataTemplate SelectTemplate(object item, DependencyObject container) =>
        container is FrameworkElement { TemplatedParent: ComboBoxItem } ? Choice : Badge;
}

public partial class MainWindow
{
    private readonly PartListFilter _partFilter = new();
    private ListCollectionView _partView = null!;
    private PartFilterField _filterField;

    private void InitializePartFilters()
    {
        // A separate view keeps the project, nesting sidebar and saved quantities independent of filters.
        _partView = new ListCollectionView(_vm.Parts);
        foreach (var property in new[]
        {
            nameof(PartItem.Name), nameof(PartItem.MaterialThicknessLabel), nameof(PartItem.AssignedPreset),
            nameof(PartItem.Width), nameof(PartItem.Height), nameof(PartItem.QuantityProgress),
            nameof(PartItem.Priority), nameof(PartItem.Flip), nameof(PartItem.Info), nameof(PartItem.Error),
            nameof(PartItem.TextInfo)
        })
            _partView.LiveFilteringProperties.Add(property);
        PartsGrid.ItemsSource = _partView;
        ((INotifyCollectionChanged)_partView).CollectionChanged += (_, _) => UpdatePartSelectionSummary();
        UpdateFilterHeaders();
    }

    private bool CommitPartEdits() =>
        PartsGrid.CommitEdit(DataGridEditingUnit.Cell, true) && PartsGrid.CommitEdit(DataGridEditingUnit.Row, true);

    // Live filtering runs on the dispatcher. Check the predicate again if the user edits and
    // immediately presses F5 or Delete, before the view has had time to discard a hidden row.
    private List<PartItem> SelectedVisibleParts() =>
        PartsGrid.SelectedItems.OfType<PartItem>().Where(_partFilter.Matches).ToList();

    private void SetSelectedPriority(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PriorityOption option } || !_vm.IsIdle || !CommitPartEdits()) return;
        var selected = SelectedVisibleParts();
        PartsGrid.ContextMenu.IsOpen = false;
        foreach (var part in selected) part.Priority = option.Level;
    }

    private void PartToolbar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the search and the selection actions accessible on narrow windows.
        bool stacked = e.NewSize.Width < 850;
        Grid.SetRow(PartRowActions, stacked ? 1 : 0);
        Grid.SetColumn(PartRowActions, stacked ? 0 : 1);
        PartRowActions.Margin = new Thickness(0, stacked ? 6 : 0, 0, 0);
    }

    private void UpdateFilterHeaders()
    {
        var sort = _partView.CustomSort as PartListSort;
        foreach (var column in PartsGrid.Columns)
            if (Enum.TryParse<PartFilterField>(column.SortMemberPath, out var field))
            {
                column.SortDirection = sort?.Field == field ? sort.Direction : null;
                column.HeaderTemplate = (DataTemplate)FindResource(
                    _partFilter[field].Active ? "PartFilteredHeader" : "PartFilterHeader");
            }
    }

    private void ApplyPartSort(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsIdle || !CommitPartEdits()) return;
        PartFilterPopup.IsOpen = false;
        var sort = sender == PartSortClear ? null : new PartListSort(_filterField,
            sender == PartSortAscending ? ListSortDirection.Ascending : ListSortDirection.Descending);
        using (_partView.DeferRefresh()) SetPartSort(sort);
        UpdateFilterHeaders();
    }

    private void SetPartSort(PartListSort? sort)
    {
        // CustomSort needs explicit property names to follow edits in a live WPF view.
        _partView.LiveSortingProperties.Clear();
        if (sort != null)
        {
            _partView.LiveSortingProperties.Add(sort.Field.ToString());
            _partView.LiveSortingProperties.Add(nameof(PartItem.Sequence));
        }
        _partView.CustomSort = sort;
        _partView.IsLiveSorting = sort != null;
    }

    private void RefreshPartFilters(bool clearSort = false)
    {
        using (_partView.DeferRefresh())
        {
            if (clearSort) SetPartSort(null);
            _partView.IsLiveFiltering = _partFilter.Active;
            _partView.Filter = _partFilter.Active ? item => _partFilter.Matches((PartItem)item) : null;
        }
        ClearPartFilters.IsEnabled = _partFilter.Active;
        UpdateFilterHeaders();
    }

    private void PartSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (_partView == null || !CommitPartEdits()) return;
        string query = PartSearch.Text.Trim();
        if (_partFilter.Search == query) return;
        _partFilter.Search = query;
        RefreshPartFilters();
    }

    private void ClearPartFilters_Click(object sender, RoutedEventArgs e) => ResetPartFilters(clearSort: false);

    private void ResetPartFilters(bool clearSort = true)
    {
        PartFilterPopup.IsOpen = false;
        if ((!_partFilter.Active && !(clearSort && _partView.CustomSort != null)) || !CommitPartEdits()) return;
        _partFilter.Clear();
        PartSearch.Clear();
        RefreshPartFilters(clearSort);
    }

    private void OpenPartFilter(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        DependencyObject? parent = button;
        while (parent != null && parent is not DataGridColumnHeader)
            parent = VisualTreeHelper.GetParent(parent);
        if (parent is not DataGridColumnHeader header ||
            !Enum.TryParse(header.Column.SortMemberPath, out _filterField) || !CommitPartEdits()) return;

        var direction = header.Column.SortDirection;
        PartSortAscending.Style = (Style)FindResource(direction == ListSortDirection.Ascending ? "PrimaryButton" : "BaseButton");
        PartSortDescending.Style = (Style)FindResource(direction == ListSortDirection.Descending ? "PrimaryButton" : "BaseButton");
        PartSortClear.Visibility = _partView.CustomSort == null ? Visibility.Collapsed : Visibility.Visible;
        PartSortTitle.Text = _filterField switch
        {
            PartFilterField.Quantity => "Xếp theo tổng số lượng",
            PartFilterField.MaterialThicknessLabel => "Xếp theo vật liệu rồi độ dày",
            _ => $"Xếp theo {header.Column.Header}"
        };
        var rule = _partFilter[_filterField];
        bool text = _filterField is PartFilterField.Name or PartFilterField.Info;
        bool range = _filterField is PartFilterField.Width or PartFilterField.Height;
        PartFilterTitle.Text = text ? $"{header.Column.Header} chứa" : $"Lọc theo {header.Column.Header}";
        PartFilterText.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
        PartFilterErrors.Visibility = _filterField == PartFilterField.Info ? Visibility.Visible : Visibility.Collapsed;
        PartFilterRange.Visibility = range ? Visibility.Visible : Visibility.Collapsed;
        PartFilterChoices.Visibility = text || range ? Visibility.Collapsed : Visibility.Visible;
        PartFilterText.Text = rule.Text;
        PartFilterErrors.IsChecked = rule.ErrorsOnly;
        PartFilterMin.Text = rule.Min?.ToString(CultureInfo.CurrentCulture) ?? "";
        PartFilterMax.Text = rule.Max?.ToString(CultureInfo.CurrentCulture) ?? "";
        PartFilterError.Visibility = Visibility.Collapsed;
        PartFilterValues.Children.Clear();
        if (!text && !range) PopulateFilterChoices(rule);
        PartFilterPopup.PlacementTarget = button;
        PartFilterPopup.IsOpen = true;
        if (text) { PartFilterText.Focus(); PartFilterText.SelectAll(); }
        else if (range) PartFilterMin.Focus();
        else PartFilterAll.Focus();
    }

    private void PopulateFilterChoices(PartFilterRule rule)
    {
        void Add(string value, string? label = null)
        {
            var option = new CheckBox
            {
                Content = new TextBlock { Text = label ?? value, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 },
                ToolTip = label ?? value, Tag = value, Margin = new Thickness(0, 4, 0, 4),
                IsChecked = rule.Values == null || rule.Values.Contains(value)
            };
            option.Click += (_, _) => PartFilterAll.IsChecked =
                PartFilterValues.Children.Cast<CheckBox>().All(item => item.IsChecked == true);
            PartFilterValues.Children.Add(option);
        }
        switch (_filterField)
        {
            case PartFilterField.MaterialThicknessLabel:
                foreach (string material in _vm.Parts.Select(p => p.MaterialThicknessLabel)
                             .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase))
                    Add(material);
                break;
            case PartFilterField.Quantity:
                Add(PartListFilter.Pending);
                Add(PartListFilter.Partial);
                Add(PartListFilter.Complete);
                break;
            case PartFilterField.Priority:
                foreach (var choice in PriorityOption.Choices)
                    Add(choice.Level.ToString(CultureInfo.InvariantCulture), $"{choice.Level} · {choice.Label}");
                break;
            case PartFilterField.Flip:
                Add(PartListFilter.Flipped);
                Add(PartListFilter.Original);
                break;
        }
        PartFilterAll.IsChecked = PartFilterValues.Children.Cast<CheckBox>().All(item => item.IsChecked == true);
    }

    private void SelectFilterChoices(object sender, RoutedEventArgs e)
    {
        foreach (CheckBox option in PartFilterValues.Children) option.IsChecked = PartFilterAll.IsChecked;
    }

    private void PartFilter_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) PartFilterPopup.IsOpen = false;
        else if (e.Key == Key.Enter && e.OriginalSource is TextBoxBase) ApplyPartFilter(sender, e);
        else return;
        e.Handled = true;
    }

    private void RemovePartFilter(object sender, RoutedEventArgs e) => SetPartFilter(new());

    private void ApplyPartFilter(object sender, RoutedEventArgs e)
    {
        if (PartFilterRange.Visibility == Visibility.Visible)
        {
            if (PartFilterRule.TryRange(PartFilterMin.Text, PartFilterMax.Text, out var range))
            {
                SetPartFilter(range);
                return;
            }
            PartFilterError.Text = "Nhập số không âm, giá trị đầu không vượt quá giá trị cuối.";
        }
        else if (PartFilterText.Visibility == Visibility.Visible)
        {
            SetPartFilter(new(PartFilterText.Text.Trim(), PartFilterErrors.IsChecked == true));
            return;
        }
        else
        {
            var values = PartFilterValues.Children.Cast<CheckBox>().Where(item => item.IsChecked == true)
                .Select(item => (string)item.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (values.Count > 0)
            {
                SetPartFilter(values.Count == PartFilterValues.Children.Count ? new() : new(Values: values));
                return;
            }
            PartFilterError.Text = "Chọn ít nhất một giá trị hoặc xóa lọc cột.";
        }
        PartFilterError.Visibility = Visibility.Visible;
    }

    private void SetPartFilter(PartFilterRule rule)
    {
        PartFilterPopup.IsOpen = false;
        _partFilter[_filterField] = rule;
        RefreshPartFilters();
    }
}
