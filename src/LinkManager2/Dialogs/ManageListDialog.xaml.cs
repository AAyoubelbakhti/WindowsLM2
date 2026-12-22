using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>A category or a tag in its list, read by its name.</summary>
public sealed record ListEntry(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>What <see cref="ManageListDialog"/> does with the entries of one kind, and the text for a name already taken.</summary>
public sealed record ListOperations(
    Func<Task<IReadOnlyList<ListEntry>>> List,
    Func<string, Task> Add,
    Func<string, string, Task> Rename,
    Func<string, Task> Delete,
    string TakenKey
);

/// <summary>Adds, renames and deletes categories or tags, saying each change and leaving the focus on what it changed.</summary>
public sealed partial class ManageListDialog : ContentDialog
{
    private readonly ListOperations _operations;
    private readonly ObservableCollection<ListEntry> _items = [];
    private readonly SingleChange _changes;

    public ManageListDialog(string title, ListOperations operations)
    {
        InitializeComponent();
        _changes = new SingleChange(this, StatusBar);
        Title = title;
        AutomationProperties.SetName(ItemsList, title);
        _operations = operations;
        ItemsList.ItemsSource = _items;
        NewNameBox.OnEnter(async () => await AddAsync());
        RenameBox.OnEnter(async () => await RenameAsync());
        Loaded += async (_, _) => await ShowCountAsync();
    }

    private ListEntry? Selected => ItemsList.SelectedItem as ListEntry;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RenameBox.IsEnabled = RenameButton.IsEnabled = DeleteButton.IsEnabled = Selected is not null;
        RenameBox.Text = Selected?.Name ?? string.Empty;
        DeleteConfirmText.Text = Selected is null
            ? string.Empty
            : Strings.Format("ManageList_DeleteConfirm", Selected.Name);
    }

    private async Task ShowCountAsync()
    {
        try
        {
            await ReadAsync();
            StatusBar.Tell(
                InfoBarSeverity.Informational,
                _items.Count == 0
                    ? Strings.Get("ManageList_CountNone")
                    : Strings.Count("ManageList_CountOne", "ManageList_CountMany", _items.Count)
            );
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
    }

    private async Task ReadAsync() => _items.Become(await _operations.List());

    private async void OnAddClick(object sender, RoutedEventArgs e) => await AddAsync();

    private async Task AddAsync()
    {
        if (NewNameBox.TakeName(StatusBar) is not { } name)
            return;
        NewNameBox.Text = string.Empty;
        var added = await ChangeAsync(
            () => _operations.Add(name),
            Strings.Format("ManageList_Added", name),
            () => _items.FirstOrDefault(i => i.Name == name)
        );
        if (!added && NewNameBox.Text.Length == 0)
            NewNameBox.Text = name;
    }

    private async void OnRenameClick(object sender, RoutedEventArgs e) => await RenameAsync();

    private async Task RenameAsync()
    {
        if (Selected is not { } entry || RenameBox.TakeName(StatusBar) is not { } name)
            return;
        if (name == entry.Name)
        {
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("ManageList_SameName"));
            return;
        }
        await ChangeAsync(
            () => _operations.Rename(entry.Id, name),
            Strings.Format("ManageList_Renamed", entry.Name, name),
            () => _items.FirstOrDefault(i => i.Id == entry.Id)
        );
    }

    private async void OnDeleteConfirmClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry)
            return;
        DeleteFlyout.Hide();
        var before = _items.Select(i => i.Id).ToList();
        await ChangeAsync(
            () => _operations.Delete(entry.Id),
            Strings.Format("ManageList_Deleted", entry.Name),
            () =>
            {
                var next = RowSuccession.Of(before, entry.Id, _items.Select(i => i.Id).ToHashSet());
                return _items.FirstOrDefault(i => i.Id == next);
            }
        );
    }

    /// <summary>Makes a change, says it, and puts the focus on the entry <paramref name="target"/> finds in the list as it is then. Returns whether it was made.</summary>
    private Task<bool> ChangeAsync(Func<Task> change, string done, Func<ListEntry?> target) =>
        _changes.RunAsync(
            async () =>
            {
                await change();
                var read = await RereadAsync();
                if (target() is { } entry)
                    ItemsList.FocusRow(entry);
                else
                    NewNameBox.Focus(FocusState.Programmatic);
                StatusBar.Tell(
                    read ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                    read ? done : $"{Strings.Get("ManageList_NotRead")} {done}"
                );
            },
            _operations.TakenKey
        );

    /// <summary>Reads the list after a change, which was made even if this fails, and returns whether it could.</summary>
    private async Task<bool> RereadAsync()
    {
        try
        {
            await ReadAsync();
            return true;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("reread list", ex);
            return false;
        }
    }
}
