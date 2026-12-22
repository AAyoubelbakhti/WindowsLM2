using LinkManager2.Data;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace LinkManager2;

/// <summary>Moves from the row with the focus to the next whose title starts with the letter or digit pressed, going round on repeats.</summary>
internal sealed class TypeAheadNavigation(ListView list, Func<object, string> titleOf, Action<object> goTo)
{
    /// <summary>Handles a key press; returns true when it moved to a row.</summary>
    public bool TrySelect(VirtualKey key)
    {
        if (ToChar(key) is not { } initial)
            return false;
        var titles = list.Items.Select(titleOf).ToList();
        var current = list.FocusedRow() is { } row ? list.Items.IndexOf(row) : list.SelectedIndex;
        if (TypeAhead.Next(titles, current, initial) is not { } index)
            return false;
        goTo(list.Items[index]);
        return true;
    }

    private static char? ToChar(VirtualKey key) =>
        key switch
        {
            >= VirtualKey.A and <= VirtualKey.Z => (char)('A' + (key - VirtualKey.A)),
            >= VirtualKey.Number0 and <= VirtualKey.Number9 => (char)('0' + (key - VirtualKey.Number0)),
            _ => null,
        };
}
