using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>Chooses the tags of a link, or creates new ones.</summary>
public sealed partial class ItemTagsDialog : ContentDialog
{
    private readonly string _itemId;
    private readonly ObservableCollection<TagEntry> _tags = [];
    private readonly Creations _creations;
    private readonly HashSet<string> _before;

    public ItemTagsDialog(string itemId, string itemTitle)
    {
        InitializeComponent();
        _creations = new Creations(StatusBar);
        _itemId = itemId;
        ItemLabel.Text = Strings.Format("ItemTags_ItemLabel", itemTitle);
        TagsList.ItemsSource = _tags;
        foreach (var tag in App.State.Tags)
            _tags.Add(new TagEntry(tag.Id, tag.Name));
        NewTagBox.OnEnter(async () => await _creations.Add(NewTagBox, CreateAsync));
        _before = [.. App.State.TagsOf(itemId)];
        Loaded += (_, _) =>
        {
            foreach (var tag in _tags.Where(t => _before.Contains(t.Id)))
                TagsList.SelectedItems.Add(tag);
        };
    }

    private async void OnCreateClick(object sender, RoutedEventArgs e) => await _creations.Add(NewTagBox, CreateAsync);

    private async Task<bool> CreateAsync(string name)
    {
        try
        {
            var created = await App.State.AddTagAsync(name);
            var entry = new TagEntry(created.Id, created.Name);
            _tags.Add(entry);
            TagsList.SelectedItems.Add(entry);
            StatusBar.Tell(InfoBarSeverity.Success, Strings.Format("AddEdit_TagCreated", name));
            return true;
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex, "Error_TagTaken"));
            return false;
        }
    }

    private async void OnSaveClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var def = args.GetDeferral();
        try
        {
            _creations.AddWritten(NewTagBox, CreateAsync);
            if (!await _creations.SettleAsync())
                return;
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("AddEdit_Saving"));
            await App.State.AskAsync(SaveAsync);
            args.Cancel = false;
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
        finally
        {
            def.Complete();
        }
    }

    /// <summary>Makes on the link the changes the user made to its tags, leaving those another device may have made since.</summary>
    private async Task SaveAsync(ItemsRepository repository)
    {
        var chosen = TagsList.SelectedItems.OfType<TagEntry>().Select(t => t.Id).ToList();
        var current = await repository.GetItemTagIdsAsync(_itemId);
        await repository.SetItemTagsAsync(
            _itemId,
            [.. current.Except(_before.Except(chosen)).Union(chosen.Except(_before))]
        );
    }
}
