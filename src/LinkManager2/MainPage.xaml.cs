using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Navigation;

namespace LinkManager2;

/// <summary>
/// The list of links. The page stays alive while the settings are open, with its search, filters and selection, and
/// starts afresh with each account. Its handlers are split by area in the MainPage.Startup, Search, Selection,
/// ItemActions, Library and Undo partials.
/// </summary>
public sealed partial class MainPage : Page
{
    private static readonly TimeSpan SearchPause = TimeSpan.FromMilliseconds(160);

    public ObservableCollection<ItemViewModel> Visible { get; } = [];

    private readonly TypeAheadNavigation _typeAhead;
    private readonly RangeSelection _range;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _searchDebounce;
    private FilterState _filters = new();
    private bool _loading;
    private bool _started;
    private bool _refreshing;
    private Action? _whenLoaded;
    private int _lastSelectionCount;
    private UndoAction? _lastUndo;

    public MainPage()
    {
        InitializeComponent();
        _typeAhead = new TypeAheadNavigation(ItemsList, row => ((ItemViewModel)row).Title, GoTo);
        _range = new RangeSelection(ItemsList);
        _searchDebounce = DispatcherQueue.CreateTimer();
        _searchDebounce.Interval = SearchPause;
        _searchDebounce.IsRepeating = false;
        _searchDebounce.Tick += (_, _) => ApplySearch();
        Loaded += OnLoaded;
        WatchNetwork();
    }

    /// <summary>Comes back from the settings as it was, or starts afresh for the account that has just come in.</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.NavigationMode == NavigationMode.Back)
        {
            _whenLoaded ??= () => SettingsButton.Focus(FocusState.Programmatic);
            return;
        }
        _started = false;
        _lastUndo = null;
        _filters = new FilterState();
        SearchBox.Text = string.Empty;
        Visible.Clear();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var asked = _whenLoaded;
        _whenLoaded = null;
        _loading |= !_started;
        RefreshVisible();
        if (_started)
        {
            asked?.Invoke();
            return;
        }
        _started = true;
        await StartAsync(asked);
    }

    /// <summary>Runs <paramref name="action"/> now, or as soon as the page is on screen, in place of what it would do then.</summary>
    private void OnceLoaded(Action action)
    {
        if (IsLoaded)
            action();
        else
            _whenLoaded = action;
    }

    /// <summary>Puts the focus on the selected link, or on the first one, and says why when there is none.</summary>
    public void FocusList() =>
        OnceLoaded(() =>
        {
            if ((ItemsList.SelectedItem ?? Visible.FirstOrDefault()) is { } row)
                GoTo(row);
            else if (_loading)
                SetStatus(Strings.Get("Startup_Loading"));
            else
            {
                RecoverFocus();
                SetStatus(EmptyText());
            }
        });

    /// <summary>Selects <paramref name="row"/> and puts the focus on it, from where Shift then selects.</summary>
    private void GoTo(object row)
    {
        ItemsList.FocusRow(row);
        _range.StartAt(row);
    }

    public void FocusSearch() => OnceLoaded(() => SearchBox.Focus(FocusState.Programmatic));

    /// <summary>
    /// Brings the list to the current filters reusing the row of every item still shown. The rows selected and the one
    /// with the focus stay so wherever they go. When the one with the focus leaves the list, though its element may hold
    /// it a moment more, the next gets it, also when it was in the actions on several, which go away with them; when none
    /// is left selected, the one after the first that was is. The selection is told once it is settled, as a row that
    /// moves leaves it for a moment.
    /// </summary>
    private void RefreshVisible()
    {
        DropMissingFilters();
        var before = Visible.Select(row => row.Id).ToList();
        var chosen = SelectedItems.ConvertAll(row => row.Id);
        var selected = chosen.FirstOrDefault();
        var inActions = BulkBar.HasFocus();
        var focused = inActions ? selected : (ItemsList.FocusedRow() as ItemViewModel)?.Id;
        _refreshing = true;
        Visible.Become(RowsToShow());
        foreach (var row in chosen.Select(RowOf).OfType<ItemViewModel>().Except(SelectedItems))
            ItemsList.SelectedItems.Add(row);

        var noneSelected = ItemsList.SelectedItems.Count == 0;
        var focusLeft = inActions
            ? ItemsList.SelectedItems.Count < 2
            : RowOf(focused) is null || (ItemsList.FocusedRow() as ItemViewModel)?.Id != focused;
        if (focused is not null && focusLeft)
        {
            if ((RowOf(focused) ?? RowAfter(focused, before)) is not { } row)
                SearchBox.Focus(FocusState.Programmatic);
            else if (noneSelected)
                GoTo(row);
            else
                ItemsList.FocusRow(row, select: false);
        }
        else if (selected is not null && noneSelected)
        {
            ItemsList.SelectedItem = RowAfter(selected, before);
        }
        _refreshing = false;
        ShowSelection();
        UpdateFiltersStatus();
        UpdateEmptyState();
    }

    private ItemViewModel? RowOf(string? id) => Visible.FirstOrDefault(row => row.Id == id);

    /// <summary>The row that takes the place of the one <paramref name="lost"/>, which left the list, in the order they had <paramref name="before"/>.</summary>
    private ItemViewModel? RowAfter(string lost, IReadOnlyList<string> before) =>
        RowSuccession.Of(before, lost, Visible.Select(row => row.Id).ToHashSet()) is { } next ? RowOf(next) : null;

    /// <summary>Stops filtering by a category or a tag that no longer exists, which would leave the list empty for no reason in sight.</summary>
    private void DropMissingFilters()
    {
        if (App.State.Categories.All(c => c.Id != _filters.CategoryId))
            _filters.CategoryId = null;
        if (App.State.Tags.All(t => t.Id != _filters.TagId))
            _filters.TagId = null;
    }

    private List<ItemViewModel> RowsToShow()
    {
        var names = App.State.Categories.ToDictionary(c => c.Id, c => c.Name);
        var rows = Visible.ToDictionary(row => row.Id);
        var waiting = App.State.WaitingItems();
        var next = new List<ItemViewModel>();
        foreach (var item in _filters.Apply(App.State.Items, names, App.State.ItemHasTag))
        {
            var category = item.CategoryId is null ? null : names.GetValueOrDefault(item.CategoryId);
            if (rows.TryGetValue(item.Id, out var row))
                row.UpdateSource(item, category, waiting.Contains(item.Id));
            else
                row = new ItemViewModel(item, category, waiting.Contains(item.Id));
            next.Add(row);
        }
        return next;
    }

    private void UpdateEmptyState()
    {
        var empty = Visible.Count == 0 && !_loading;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty)
            EmptyStateText.Text = EmptyText();
    }

    private string EmptyText() =>
        Strings.Get(
            _filters.ActiveCount > 0 || !string.IsNullOrWhiteSpace(_filters.Search)
                ? "Main_EmptyFiltered"
                : "Main_EmptyNone"
        );

    /// <summary>Gives the row what the screen reader says of it, which has to be on the row itself: it does not look inside.</summary>
    private void OnRowShown(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue)
            return;
        BindToRow(args, AutomationProperties.NameProperty, nameof(ItemViewModel.AccessibleName));
        BindToRow(args, AutomationProperties.HelpTextProperty, nameof(ItemViewModel.Details));
    }

    private static void BindToRow(ContainerContentChangingEventArgs args, DependencyProperty property, string path) =>
        BindingOperations.SetBinding(
            args.ItemContainer,
            property,
            new Binding { Source = args.Item, Path = new PropertyPath(path) }
        );

    /// <summary>Shows what changed from outside the page, as a link saved from the tray.</summary>
    public void ShowChanges() => RefreshVisible();

    /// <summary>Tells something in the page's line of status or, if the user has gone to another page meanwhile, where they are.</summary>
    public void SetStatus(string text)
    {
        if (IsLoaded)
            StatusText.Tell(text);
        else
            App.MainWindow.SetStatus(text);
    }

    /// <summary>Whether the page's shortcuts apply: not behind an open dialog.</summary>
    private static bool TakesShortcuts => !DialogHelper.IsOpen;
}
