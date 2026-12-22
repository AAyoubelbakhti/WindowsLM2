using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>Adds a link or edits one. It saves before it closes, so what was written is never lost to a failure.</summary>
public sealed partial class AddEditDialog : ContentDialog
{
    private readonly Item? _initial;
    private readonly ObservableCollection<TagEntry> _tags = [];
    private readonly Creations _creations;
    private string? _acceptedDuplicate;
    private Lookup? _lookup;

    /// <summary>What was saved, once it closes with the primary button.</summary>
    internal LinkEditor.Saved? Saved { get; private set; }

    public AddEditDialog(Item? initial, string title, string value)
    {
        InitializeComponent();
        _creations = new Creations(StatusBar);
        _initial = initial;
        Title = Strings.Get(initial is null ? "AddEdit_TitleAdd" : "AddEdit_TitleEdit");
        TitleBox.Text = title;
        ValueBox.Text = value;
        DescriptionBox.Text = initial?.Description ?? string.Empty;

        CategoryCombo.Items.Add(new CategoryOption(null, Strings.Get("AddEdit_NoCategory")));
        foreach (var category in App.State.Categories)
            CategoryCombo.Items.Add(new CategoryOption(category.Id, category.Name));
        CategoryCombo.SelectedItem =
            CategoryCombo.Items.Cast<CategoryOption>().FirstOrDefault(o => o.Id == initial?.CategoryId)
            ?? CategoryCombo.Items[0];

        QuickCreatePanel.Visibility = initial is null ? Visibility.Visible : Visibility.Collapsed;
        TagsList.ItemsSource = _tags;
        foreach (var tag in App.State.Tags)
            _tags.Add(new TagEntry(tag.Id, tag.Name));

        NewCategoryBox.OnEnter(async () => await _creations.Add(NewCategoryBox, CreateCategoryAsync));
        NewTagBox.OnEnter(async () => await _creations.Add(NewTagBox, CreateTagAsync));
        Loaded += (_, _) => TitleBox.Focus(FocusState.Programmatic);
    }

    private async void OnCreateCategory(object sender, RoutedEventArgs e) => await _creations.Add(NewCategoryBox, CreateCategoryAsync);

    private async Task<bool> CreateCategoryAsync(string name)
    {
        try
        {
            var created = await App.State.AddCategoryAsync(name);
            var option = new CategoryOption(created.Id, created.Name);
            CategoryCombo.Items.Add(option);
            CategoryCombo.SelectedItem = option;
            StatusBar.Tell(InfoBarSeverity.Success, Strings.Format("AddEdit_CategoryCreated", name));
            return true;
        }
        catch (Exception ex)
        {
            StatusBar.Tell(
                InfoBarSeverity.Error,
                Strings.Format("AddEdit_CategoryNotCreated", name, Failure.Describe(ex, "Error_CategoryTaken"))
            );
            return false;
        }
    }

    private async void OnCreateTag(object sender, RoutedEventArgs e) => await _creations.Add(NewTagBox, CreateTagAsync);

    private async Task<bool> CreateTagAsync(string name)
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
            StatusBar.Tell(
                InfoBarSeverity.Error,
                Strings.Format("AddEdit_TagNotCreated", name, Failure.Describe(ex, "Error_TagTaken"))
            );
            return false;
        }
    }

    private async void OnSaveClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var deferral = args.GetDeferral();
        try
        {
            _creations.AddWritten(NewCategoryBox, CreateCategoryAsync);
            _creations.AddWritten(NewTagBox, CreateTagAsync);
            if (!await _creations.SettleAsync() || await ReadFieldsAsync() is not { } fields)
                return;
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("AddEdit_Saving"));
            Saved = await SaveAsync(fields);
            args.Cancel = false;
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
            if (SyncErrors.Of(ex) == SyncProblem.DuplicateTitle)
                TitleBox.Focus(FocusState.Programmatic);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task<LinkEditor.Saved> SaveAsync(ItemFields fields)
    {
        if (_initial is not null)
        {
            var edited = await App.State.UpdateItemAsync(_initial.Id, fields);
            return new LinkEditor.Saved(
                _initial.Id,
                Strings.Format(edited == WriteOutcome.Done ? "Actions_Updated" : "Actions_UpdateQueued", fields.Title),
                edited
            );
        }
        var tagIds = TagsList.SelectedItems.Cast<TagEntry>().Select(t => t.Id).ToList();
        var (item, added) = await App.State.AddItemAsync(fields, tagIds);
        return new LinkEditor.Saved(
            item.Id,
            Strings.Format(added == WriteOutcome.Done ? "Actions_Added" : "Actions_AddQueued", fields.Title),
            added
        );
    }

    /// <summary>What is written, once it can be saved; otherwise null, having said what is missing and gone to it.</summary>
    private async Task<ItemFields?> ReadFieldsAsync()
    {
        if (ReadTarget() is not { } target)
        {
            Ask(ValueBox, "AddEdit_InvalidValue");
            return null;
        }
        if (string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("AddEdit_SearchingTitle"));
            await SuggestTitleAsync();
            Ask(
                TitleBox,
                string.IsNullOrWhiteSpace(TitleBox.Text) ? "AddEdit_TitleRequired" : "AddEdit_TitleSuggested"
            );
            TitleBox.SelectAll();
            return null;
        }
        if (_initial is null && DuplicateOf(target.Value) is { } existing && _acceptedDuplicate != target.Value)
        {
            _acceptedDuplicate = target.Value;
            StatusBar.Tell(InfoBarSeverity.Warning, Strings.Format("AddEdit_Duplicate", existing.Title));
            return null;
        }
        var category = (CategoryCombo.SelectedItem as CategoryOption)?.Id;
        return new ItemFields(TitleBox.Text, target.Value, target.Type, category, DescriptionBox.Text);
    }

    /// <summary>What is written as the link. The one it had stays good though it is not one this app would take, as another may have saved it.</summary>
    private LinkTarget? ReadTarget() =>
        _initial is { } item && ValueBox.Text.Trim() == item.Value
            ? new LinkTarget(item.Value, item.Type)
            : Validation.Parse(ValueBox.Text);

    private static Item? DuplicateOf(string value) =>
        App.State.Items.FirstOrDefault(i => i.Value.Equals(value, StringComparison.OrdinalIgnoreCase));

    private void Ask(TextBox box, string key)
    {
        StatusBar.Tell(InfoBarSeverity.Warning, Strings.Get(key));
        box.Focus(FocusState.Programmatic);
    }

    private async void OnValueLostFocus(object sender, RoutedEventArgs e)
    {
        if (await SuggestTitleAsync())
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Format("AddEdit_TitleFound", TitleBox.Text));
    }

    /// <summary>Fills an empty title with that of the page, if the server can read it, and returns whether it did. Each address is looked up once, though leaving its box and saving both ask for it.</summary>
    private async Task<bool> SuggestTitleAsync()
    {
        if (
            !string.IsNullOrWhiteSpace(TitleBox.Text)
            || Validation.Parse(ValueBox.Text) is not { Type: ItemTypes.Url } target
        )
            return false;
        if (_lookup?.Address != target.Value)
            _lookup = new Lookup(target.Value, MetadataFetcher.FetchAsync(target.Value));
        var metadata = await _lookup.Metadata;
        if (string.IsNullOrWhiteSpace(metadata?.Title) || !string.IsNullOrWhiteSpace(TitleBox.Text))
            return false;
        TitleBox.Text = metadata.Title;
        return true;
    }

    private sealed record Lookup(string Address, Task<MetadataResult?> Metadata);

    private sealed record CategoryOption(string? Id, string Name)
    {
        public override string ToString() => Name;
    }
}
