using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace LinkManager2;

/// <summary>Search box, suggestions, filters dialog and the filters/results live regions.</summary>
public sealed partial class MainPage : Page
{
    private const int MaxSuggestions = 8;

    /// <summary>Searches for what is typed once the user stops, and at once for what the box goes back to when they leave the suggestions.</summary>
    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            if (sender.Text != _filters.Search)
                ApplySearch();
            return;
        }
        _undoIsLatest = false;
        UpdateSuggestions(sender.Text);
        _searchDebounce.Start();
    }

    /// <summary>Searches for the suggestion under the arrows without a word, as the screen reader is saying it. Enter tells how many results it has.</summary>
    private void OnSuggestionChosen(
        AutoSuggestBox sender,
        AutoSuggestBoxSuggestionChosenEventArgs args
    )
    {
        if (args.SelectedItem is not string title)
            return;
        sender.Text = title;
        Search();
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => ApplySearch();

    private void ApplySearch()
    {
        Search();
        AnnounceResultCount();
    }

    private void Search()
    {
        _searchDebounce.Stop();
        _filters.Search = SearchBox.Text;
        RefreshVisible();
    }

    private void UpdateSuggestions(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            SearchBox.ItemsSource = null;
            return;
        }
        SearchBox.ItemsSource = App
            .State.Items.Where(i => FilterState.Matches(i.Title, query.Trim()))
            .Select(i => i.Title)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxSuggestions)
            .ToList();
    }

    private void OnSearchShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = TakesShortcuts;
        if (TakesShortcuts)
            FocusSearch();
    }

    private async void OnFiltersShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = TakesShortcuts;
        if (TakesShortcuts)
            await ChooseFiltersAsync();
    }

    private async void OnFiltersClick(object sender, RoutedEventArgs e) => await ChooseFiltersAsync();

    private async Task ChooseFiltersAsync()
    {
        var dlg = new FiltersDialog(_filters, App.State.Categories, App.State.Tags)
        {
            XamlRoot = XamlRoot,
        };
        var result = await dlg.ShowGuardedAsync();
        if (result == ContentDialogResult.Primary || result == ContentDialogResult.Secondary)
        {
            _filters = dlg.Result;
            _filters.Search = SearchBox.Text;
            RefreshVisible();
            AnnounceResultCount();
        }
    }

    private void AnnounceResultCount()
    {
        var n = Visible.Count;
        SetStatus(
            n == 0 ? EmptyText() : Strings.Count("Main_Results_One", "Main_Results_Many", n)
        );
    }

    private void UpdateFiltersStatus()
    {
        var count = _filters.ActiveCount;
        FiltersButton.Content =
            count > 0 ? Strings.Format("Main_FiltersCount", count) : Strings.Get("Main_Filters");

        if (count == 0 && _filters.Sort == SortKey.AlphaAsc)
        {
            SetFiltersStatusText(string.Empty);
            return;
        }

        var parts = new List<string>();
        if (_filters.Type != FilterType.All)
            parts.Add(
                Strings.Get(
                    _filters.Type == FilterType.Url ? "Main_FilterTypeUrls" : "Main_FilterTypePaths"
                )
            );
        if (_filters.CategoryId is not null)
            parts.Add(
                Strings.Format(
                    "Main_FilterCategory",
                    App.State.Categories.First(c => c.Id == _filters.CategoryId).Name
                )
            );
        if (_filters.TagId is not null)
            parts.Add(
                Strings.Format(
                    "Main_FilterTag",
                    App.State.Tags.First(t => t.Id == _filters.TagId).Name
                )
            );
        if (_filters.FavoritesOnly)
            parts.Add(Strings.Get("Main_FilterFavorites"));
        if (_filters.BrokenOnly)
            parts.Add(Strings.Get("Main_FilterBroken"));
        if (_filters.Sort != SortKey.AlphaAsc)
            parts.Add(
                _filters.Sort switch
                {
                    SortKey.AlphaDesc => Strings.Get("Main_SortAlphaDesc"),
                    SortKey.DateDesc => Strings.Get("Main_SortDateDesc"),
                    SortKey.DateAsc => Strings.Get("Main_SortDateAsc"),
                    SortKey.UsageDesc => Strings.Get("Main_SortUsageDesc"),
                    SortKey.CategoryAsc => Strings.Get("Main_SortCategory"),
                    _ => "",
                }
            );
        SetFiltersStatusText(Strings.Format("Main_FiltersActive", string.Join(", ", parts)));
    }

    /// <summary>Shows the filters in use, or hides their line, and has the screen reader say them only when they change.</summary>
    private void SetFiltersStatusText(string text)
    {
        FiltersStatus.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (FiltersStatus.Text == text)
            return;
        if (text.Length == 0)
            FiltersStatus.Text = text;
        else
            FiltersStatus.Tell(text);
    }
}
