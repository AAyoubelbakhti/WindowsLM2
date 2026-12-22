using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LinkManager2;

/// <summary>Changes to the list and how the last one is undone.</summary>
public sealed partial class MainPage : Page
{
    /// <summary>Whether nothing has been typed in the search since the last change that can be undone.</summary>
    private bool _undoIsLatest;

    private sealed record UndoAction(string Description, IReadOnlyList<ItemChange> Changes);

    /// <summary>
    /// Makes <paramref name="changes"/> and says <paramref name="done"/>, or <paramref name="queued"/> when they wait
    /// for the connection, or that some of the links were gone; <paramref name="undo"/> is then what Ctrl+Z does. A failure is said with the text
    /// <paramref name="errorKey"/> and changes nothing.
    /// </summary>
    private async Task ChangeAsync(
        IReadOnlyList<ItemChange> changes,
        UndoAction? undo,
        string done,
        string queued,
        string errorKey
    )
    {
        try
        {
            var outcome = await App.State.ApplyAsync(changes);
            if (undo is not null)
            {
                _lastUndo = undo;
                _undoIsLatest = true;
            }
            RefreshVisible();
            if (AccountExit.LeaveIfSignedOut())
                return;
            SetStatus(
                outcome switch
                {
                    WriteOutcome.Done => done,
                    WriteOutcome.SomeGone => Strings.Get("Main_BulkSomeGone"),
                    _ => queued,
                }
            );
        }
        catch (Exception ex)
        {
            RefreshVisible();
            if (!AccountExit.LeaveIfSignedOut())
                SetStatus(Strings.Format(errorKey, Failure.Describe(ex)));
        }
    }

    /// <summary>
    /// Undoes the last change to the list with Ctrl+Z in the search when it came after what is typed there, as the focus goes
    /// to the search on its own once no link is left in sight. Otherwise the box, which takes the key before the shortcuts
    /// of the page, undoes its text.
    /// </summary>
    private async void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var isUndo = e.Key == VirtualKey.Z && IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Shift) && !IsDown(VirtualKey.Menu);
        if (!isUndo || !_undoIsLatest || _lastUndo is null || !TakesShortcuts)
            return;
        e.Handled = true;
        await UndoAsync();
    }

    private async void OnUndoShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = TakesShortcuts;
        if (TakesShortcuts)
            await UndoAsync();
    }

    /// <summary>
    /// Reverts the last archive or delete, which is no longer the last from the start, as another can be made before the
    /// server answers; if it fails it can be tried again. The focus goes to what comes back, unless the user has moved it.
    /// A title taken meanwhile gets a number and a category deleted meanwhile is left out, so that nothing deleted is lost.
    /// </summary>
    private async Task UndoAsync()
    {
        if (_lastUndo is not { } undo)
        {
            SetStatus(Strings.Get("Main_UndoNothing"));
            return;
        }
        _lastUndo = null;
        var focused = FocusManager.GetFocusedElement(XamlRoot);
        SetStatus(Strings.Get("Main_Undoing"));
        try
        {
            var notes = await App.State.SettleAsync(undo.Changes);
            RefreshVisible();
            if (AccountExit.LeaveIfSignedOut())
                return;
            var back = undo.Changes.Select(c => c.ItemId).ToHashSet();
            var isFocusFree = FocusIsLost || IsLoaded && !DialogHelper.IsOpen && FocusManager.GetFocusedElement(XamlRoot) == focused;
            if (isFocusFree && Visible.FirstOrDefault(row => back.Contains(row.Id)) is { } restored)
                GoTo(restored);
            SetStatus(
                App.State.Items.Any(i => back.Contains(i.Id))
                    ? $"{Strings.Format("Main_UndoDone", undo.Description)}. {notes}".TrimEnd()
                    : Strings.Format("Main_UndoFailed", notes)
            );
        }
        catch (Exception ex)
        {
            _lastUndo ??= undo;
            RefreshVisible();
            if (!AccountExit.LeaveIfSignedOut())
                SetStatus(Strings.Format("Main_UndoFailed", Failure.Describe(ex)));
        }
    }
}
