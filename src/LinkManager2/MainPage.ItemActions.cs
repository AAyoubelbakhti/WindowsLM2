using System;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace LinkManager2;

/// <summary>The actions on one link, from its menu and the keys of the list.</summary>
public sealed partial class MainPage : Page
{
    private async void OnAddShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = TakesShortcuts;
        if (TakesShortcuts)
            await AddAsync();
    }

    private async void OnAddClick(object sender, RoutedEventArgs e) => await AddAsync();

    /// <summary>Adds a link and leaves the focus on it, if the filters let it show.</summary>
    private async Task AddAsync()
    {
        if (await LinkEditor.AddAsync(XamlRoot) is not { } saved)
            return;
        RefreshVisible();
        foreach (var row in Visible)
            if (row.Id == saved.ItemId)
            {
                ItemsList.FocusRow(row);
                break;
            }
        SetStatus(saved.Message);
        await CompleteAsync(saved);
    }

    private async void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (Current is { } row)
            await EditAsync(row.Source);
    }

    private async Task EditAsync(Item item)
    {
        if (await LinkEditor.EditAsync(XamlRoot, item) is not { } saved)
            return;
        RefreshVisible();
        SetStatus(saved.Message);
    }

    /// <summary>Shows the notes the server finds for a new link once it has them.</summary>
    private async Task CompleteAsync(LinkEditor.Saved saved)
    {
        if (await LinkEditor.CompleteAsync(saved))
            RefreshVisible();
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    /// <summary>Fits the menu to its row: only the actions chosen in the settings, and the words for the state it is in.</summary>
    private void OnContextMenuOpening(object sender, object e)
    {
        var settings = App.State.Settings;
        foreach (var entry in ItemContextMenu.Items)
            if (entry is MenuFlyoutItem { Tag: string action } item)
                item.Visibility =
                    settings?.IsActionVisible(action) ?? true
                        ? Visibility.Visible
                        : Visibility.Collapsed;
        FavoriteMenuItem.Text = Strings.Get(
            Current?.IsFavorite == true ? "Main_FavoriteRemove" : "Main_FavoriteAdd"
        );
        DeleteMenuItem.KeyboardAcceleratorTextOverride = Strings.Get("Key_Delete");
    }

    private async void OnArchiveClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row)
            return;
        var item = ItemData.Of(row.Source);
        await ChangeAsync(
            [new ArchiveChange(item.Id, true)],
            new UndoAction(
                Strings.Format("Actions_UndoArchive", item.Title),
                [new ArchiveChange(item.Id, false, item)]
            ),
            Strings.Format("Actions_Archived", item.Title),
            Strings.Format("Actions_ArchiveQueued", item.Title),
            "Actions_ArchiveError"
        );
    }

    private void OnOpenClick(object sender, RoutedEventArgs e) => OpenSelected();

    private static async void BumpUsage(Item item)
    {
        item.UsageCount++;
        try
        {
            await App.State.AskAsync(r => r.BumpUsageAsync(item.Id));
        }
        catch (Exception ex)
        {
            Diagnostics.Log("bump-usage", ex);
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => CopySelected();

    private void OnShareClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row)
            return;
        try
        {
            ItemActions.Share(App.MainWindow, row.Source);
            SetStatus(Strings.Format("Actions_ShareLaunched", row.Title));
        }
        catch (Exception ex)
        {
            SetStatus(Strings.Format("Actions_ShareError", Failure.Describe(ex)));
        }
    }

    private async void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row)
            return;
        var favorite = !row.IsFavorite;
        await ChangeAsync(
            [new FavoriteChange(row.Id, favorite)],
            undo: null,
            Strings.Format(favorite ? "Actions_Favorited" : "Actions_Unfavorited", row.Title),
            Strings.Format(favorite ? "Actions_FavoriteQueued" : "Actions_UnfavoriteQueued", row.Title),
            "Actions_FavoriteError"
        );
    }

    /// <summary>Says that what was asked for a link has to wait until the server has it, if it does not yet.</summary>
    private bool TellIfUnsent(ItemViewModel row)
    {
        var unsent = App.State.UnsentItems().Contains(row.Id);
        if (unsent)
            SetStatus(Strings.Get("Actions_Unsent"));
        return unsent;
    }

    private async void OnEditTagsClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row || TellIfUnsent(row))
            return;
        var dialog = new ItemTagsDialog(row.Id, row.Title)
        {
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowGuardedAsync() != ContentDialogResult.Primary)
            return;
        try
        {
            await App.State.ReloadTagsAsync();
            RefreshVisible();
            SetStatus(Strings.Get("Actions_TagsUpdated"));
        }
        catch (Exception ex)
        {
            SetStatus($"{Strings.Get("Actions_TagsUpdated")} {Strings.Format("Main_ReloadError", Failure.Describe(ex))}");
        }
    }

    private async void OnHistoryClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row || TellIfUnsent(row))
            return;
        if (App.State.Settings is { HistoryEnabled: false })
        {
            await DialogHelper.InfoAsync(
                XamlRoot,
                Strings.Get("Actions_HistoryDisabledTitle"),
                Strings.Get("Actions_HistoryDisabledMessage")
            );
            return;
        }
        try
        {
            var entries = await App.State.AskAsync(r => r.ListHistoryAsync(row.Id));
            await new HistoryDialog(row.Title, entries) { XamlRoot = XamlRoot }.ShowGuardedAsync();
        }
        catch (Exception ex)
        {
            SetStatus(Strings.Format("Actions_HistoryError", Failure.Describe(ex)));
        }
    }

    private async void OnShareLinkClick(object sender, RoutedEventArgs e)
    {
        if (Current is { } row && !TellIfUnsent(row))
            await new ShareLinkDialog(row.Id, row.Title)
            {
                XamlRoot = XamlRoot,
            }.ShowGuardedAsync();
    }

    private async void OnEmailClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row || TellIfUnsent(row))
            return;
        var dialog = new EmailShareDialog(row.Id, row.Title) { XamlRoot = XamlRoot };
        if (await dialog.ShowGuardedAsync() == ContentDialogResult.Primary)
            SetStatus(Strings.Format("Actions_EmailSent", row.Title));
    }

    private async void OnCheckLinkClick(object sender, RoutedEventArgs e)
    {
        if (Current is not { } row || TellIfUnsent(row))
            return;
        SetStatus(Strings.Format("Actions_CheckingLink", row.Title));
        try
        {
            var status = await App.State.AskWebAsync(session => WebApi.CheckLinkAsync(row.Id, session));
            if (status is null)
            {
                SetStatus(Strings.Get("Actions_CheckLinkFailed"));
                return;
            }
            await App.State.ReloadItemsAsync();
            RefreshVisible();
            SetStatus(
                Strings.Format(
                    status switch
                    {
                        LinkStatuses.Broken => "Actions_LinkBroken",
                        LinkStatuses.Ok => "Actions_LinkOk",
                        _ => "Actions_LinkUnknown",
                    },
                    row.Title
                )
            );
        }
        catch (Exception ex)
        {
            SetStatus(Strings.Format("Actions_CheckLinkError", Failure.Describe(ex)));
        }
    }
}
