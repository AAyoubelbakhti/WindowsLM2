using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2;

/// <summary>Adds and edits links with their dialog, from the list or from anywhere else in Windows.</summary>
internal static class LinkEditor
{
    /// <summary>A link that was saved: its id, what to tell of it, and whether the server has it already.</summary>
    public sealed record Saved(string ItemId, string Message, WriteOutcome Outcome);

    /// <summary>Asks for a new link, starting from <paramref name="title"/> and <paramref name="value"/>; null when the user leaves it.</summary>
    public static Task<Saved?> AddAsync(XamlRoot root, string title = "", string value = "") =>
        ShowAsync(new AddEditDialog(null, title, value) { XamlRoot = root });

    public static Task<Saved?> EditAsync(XamlRoot root, Item item) =>
        ShowAsync(new AddEditDialog(item, item.Title, item.Value) { XamlRoot = root });

    private static async Task<Saved?> ShowAsync(AddEditDialog dialog) =>
        await dialog.ShowGuardedAsync() == ContentDialogResult.Primary ? dialog.Saved : null;

    /// <summary>Has the server look for the icon, the site and, unless the user wrote some, the notes of a new link. Returns whether there was anything to show.</summary>
    public static async Task<bool> CompleteAsync(Saved saved)
    {
        if (
            saved.Outcome == WriteOutcome.Queued
            || App.State.Items.FirstOrDefault(i => i.Id == saved.ItemId) is not { Type: ItemTypes.Url } item
        )
            return false;
        try
        {
            if (await MetadataFetcher.FetchAsync(item.Value) is not { } metadata)
                return false;
            await App.State.AskAsync(r => r.SaveMetadataAsync(item.Id, metadata));
            await App.State.ReloadItemsAsync();
            return true;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("complete link", ex);
            return false;
        }
    }
}
