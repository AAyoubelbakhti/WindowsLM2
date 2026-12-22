using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>The archived links, to bring back or delete.</summary>
public sealed partial class ArchivedDialog : ContentDialog
{
    private readonly ObservableCollection<ArchivedRow> _rows = [];
    private readonly SingleChange _changes;

    public bool Changed { get; private set; }

    public ArchivedDialog()
    {
        InitializeComponent();
        _changes = new SingleChange(this, StatusBar);
        ItemsList.ItemsSource = _rows;
        Loaded += async (_, _) => await ReadAsync();
    }

    private ArchivedRow? Selected => ItemsList.SelectedItem as ArchivedRow;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RestoreButton.IsEnabled = DeleteButton.IsEnabled = Selected is not null;
        DeleteConfirmText.Text = Selected is null
            ? string.Empty
            : Strings.Format("Archived_DeleteConfirm", Selected.Title);
    }

    private async Task ReadAsync()
    {
        try
        {
            foreach (var item in await App.State.AskAsync(r => r.ListArchivedAsync()))
                _rows.Add(new ArchivedRow(item.Id, item.Title, item.Value));
            StatusBar.Tell(
                InfoBarSeverity.Informational,
                _rows.Count == 0
                    ? Strings.Get("Archived_CountNone")
                    : Strings.Count("Archived_CountOne", "Archived_CountMany", _rows.Count)
            );
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row)
            await TakeOutAsync(row, r => r.ArchiveAsync(row.Id, false), "Archived_Restored");
    }

    private async void OnDeleteConfirmClick(object sender, RoutedEventArgs e)
    {
        DeleteFlyout.Hide();
        if (Selected is { } row)
            await TakeOutAsync(row, r => r.DeleteAsync(row.Id), "Archived_Deleted");
    }

    /// <summary>Makes <paramref name="change"/>, takes the row out, says it with the text <paramref name="doneKey"/> and goes to the next.</summary>
    private async Task TakeOutAsync(ArchivedRow row, Func<ItemsRepository, Task> change, string doneKey)
    {
        if (!await _changes.RunAsync(() => App.State.AskAsync(change)))
            return;
        Changed = true;
        ItemsList.TakeOut(_rows, row);
        StatusBar.Tell(InfoBarSeverity.Success, Strings.Format(doneKey, row.Title));
    }

    private sealed record ArchivedRow(string Id, string Title, string Value)
    {
        public override string ToString() => $"{Title}, {Value}";
    }
}
