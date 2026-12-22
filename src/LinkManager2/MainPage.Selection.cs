using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LinkManager2;

/// <summary>The selection of the list, its keys and pointer, and the actions on several links at once.</summary>
public sealed partial class MainPage : Page
{
    private ItemViewModel? _current;

    private ItemViewModel? Selected => ItemsList.SelectedItem as ItemViewModel;

    /// <summary>The link an action on one alone is about: the one the keys or the menu were called on, even with several selected.</summary>
    private ItemViewModel? Current =>
        _current is not null && ItemsList.SelectedItems.Contains(_current) ? _current : Selected;

    private List<ItemViewModel> SelectedItems =>
        ItemsList.SelectedItems.OfType<ItemViewModel>().ToList();

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing)
            return;
        _range.Forget();
        ShowSelection();
    }

    /// <summary>Shows the actions on several links while there are several selected, and says so when they come up.</summary>
    private void ShowSelection()
    {
        var count = ItemsList.SelectedItems.Count;
        BulkBar.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (count > 1)
        {
            BulkCountText.Text = Strings.Format("Main_BulkSelectedCount", count);
            if (_lastSelectionCount <= 1)
                SetStatus(Strings.Format("Main_BulkSelectedAnnounce", count));
        }
        _lastSelectionCount = count;
    }

    /// <summary>
    /// Selects the row with the focus when it is not among those selected, as after coming in with Tab or moving with
    /// Ctrl and the arrows: the keys act on the row the screen reader has just read.
    /// </summary>
    private void SelectFocused()
    {
        if (ItemsList.FocusedRow() is ItemViewModel row)
            MakeCurrent(row);
    }

    private void MakeCurrent(ItemViewModel row)
    {
        _current = row;
        if (!ItemsList.SelectedItems.Contains(row))
            ItemsList.SelectedItem = row;
    }

    private async void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var control = IsDown(VirtualKey.Control);
        if (IsDown(VirtualKey.Menu))
            return;
        if (control)
        {
            if (e.Key is not (VirtualKey.C or VirtualKey.E))
                return;
            e.Handled = true;
            SelectFocused();
            if (e.Key == VirtualKey.C)
                CopySelected();
            else if (Current is { } edited)
                await EditAsync(edited.Source);
            return;
        }
        if (RangeSelection.Moves(e.Key))
        {
            e.Handled = IsDown(VirtualKey.Shift) && TryExtendSelection(e.Key);
            return;
        }
        switch (e.Key)
        {
            case VirtualKey.Enter:
                e.Handled = true;
                if (e.KeyStatus.WasKeyDown)
                    return;
                SelectFocused();
                await OpenSelectedAsync();
                break;
            case VirtualKey.Delete:
                e.Handled = true;
                if (e.KeyStatus.WasKeyDown)
                    return;
                SelectFocused();
                await DeleteSelectedAsync();
                break;
            default:
                e.Handled = _typeAhead.TrySelect(e.Key);
                break;
        }
    }

    private bool TryExtendSelection(VirtualKey key)
    {
        _refreshing = true;
        var extended = _range.TryExtend(key);
        _refreshing = false;
        if (extended)
            ShowSelection();
        return extended;
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft
            .UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private async void OnItemDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => await OpenSelectedAsync();

    /// <summary>Selects the row the menu is asked for, under the pointer or with the focus, unless it is one of several selected, which the menu then acts on.</summary>
    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (!args.TryGetPosition(ItemsList, out _))
            SelectFocused();
        else if ((args.OriginalSource as FrameworkElement)?.DataContext is ItemViewModel row)
            MakeCurrent(row);
    }

    private async void OnBulkOpenClick(object sender, RoutedEventArgs e) => await OpenSelectedAsync();

    private void OnBulkCopyClick(object sender, RoutedEventArgs e) => CopySelected();

    private async void OnBulkDeleteClick(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private async void OnBulkCollectionClick(object sender, RoutedEventArgs e) =>
        await CreateCollectionAsync(SelectedItems);

    /// <summary>How many links open at once without asking: more are seldom what the user wants, and slow the computer down.</summary>
    private const int ManyToOpen = 10;

    /// <summary>Opens the links selected, asking first when they are many; when there are several, it says how many could be opened.</summary>
    private async Task OpenSelectedAsync()
    {
        var rows = SelectedItems;
        if (rows.Count == 0 || rows.Count > ManyToOpen && !await AcceptsOpeningAsync(rows.Count))
            return;
        var errors = rows.Select(Open).OfType<string>().ToList();
        SetStatus(
            rows.Count > 1
                ? Strings.Format("Main_BulkOpened", rows.Count - errors.Count, rows.Count)
                : errors.FirstOrDefault() ?? Strings.Format("Actions_Opened", rows[0].Title)
        );
    }

    private Task<bool> AcceptsOpeningAsync(int count) =>
        DialogHelper.ConfirmAsync(
            XamlRoot,
            Strings.Get("Main_OpenManyTitle"),
            Strings.Format("Main_OpenManyConfirm", count),
            Strings.Get("Main_OpenManyButton")
        );

    /// <summary>Opens a link and returns what went wrong, or null.</summary>
    private static string? Open(ItemViewModel row)
    {
        try
        {
            ItemActions.Open(row.Source);
            BumpUsage(row.Source);
            return null;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("open", ex);
            return Strings.Format("Actions_OpenError", Failure.Describe(ex));
        }
    }

    private void CopySelected()
    {
        var rows = SelectedItems;
        if (rows.Count == 0)
            return;
        try
        {
            ItemActions.Copy(string.Join(Environment.NewLine, rows.Select(row => row.Value)));
            if (rows.Count == 1)
                BumpUsage(rows[0].Source);
            SetStatus(
                rows.Count == 1
                    ? Strings.Format("Actions_Copied", rows[0].Title)
                    : Strings.Format("Main_BulkCopied", rows.Count)
            );
        }
        catch (Exception ex)
        {
            SetStatus(Strings.Format("Actions_CopyError", Failure.Describe(ex)));
        }
    }

    /// <summary>Deletes the links selected, once confirmed, keeping how to bring them back with their tags.</summary>
    private async Task DeleteSelectedAsync()
    {
        var items = SelectedItems.ConvertAll(row => row.Source);
        if (items.Count == 0)
            return;
        var single = items.Count == 1 ? items[0].Title : null;
        var confirmed = await DialogHelper.ConfirmAsync(
            XamlRoot,
            Strings.Get(single is null ? "Main_BulkDeleteTitle" : "Actions_DeleteConfirmTitle"),
            single is null
                ? Strings.Format("Main_BulkDeleteConfirm", items.Count)
                : Strings.Format("Actions_DeleteConfirmMessage", single),
            Strings.Get("Actions_DeleteConfirmButton"),
            Strings.Get("Common_Cancel")
        );
        if (!confirmed)
            return;
        var undo = new UndoAction(
            single is null
                ? Strings.Format("Main_UndoDeleteMany", items.Count)
                : Strings.Format("Actions_UndoDelete", single),
            items.ConvertAll<ItemChange>(i => new InsertChange(
                ItemData.Of(i),
                App.State.TagsOf(i.Id),
                Restores: true
            ))
        );
        if (single is null)
            SetStatus(Strings.Format("Main_BulkDeleting", items.Count));
        await ChangeAsync(
            items.ConvertAll<ItemChange>(i => new DeleteChange(i.Id)),
            undo,
            single is null
                ? Strings.Format("Main_BulkDeleted", items.Count)
                : Strings.Format("Actions_Deleted", single),
            single is null
                ? Strings.Format("Main_BulkQueuedOnly", items.Count)
                : Strings.Format("Actions_DeleteQueued", single),
            "Actions_DeleteError"
        );
    }
}
