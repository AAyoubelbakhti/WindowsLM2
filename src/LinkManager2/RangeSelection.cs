using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Windows.System;

namespace LinkManager2;

/// <summary>
/// Selects several rows in a row with Shift from one the app went to. The list alone starts from the last row the user
/// went to with the arrows or the pointer, as it is not told of any other, and would select all that lies between.
/// </summary>
internal sealed class RangeSelection(ListView list)
{
    private object? _start;

    /// <summary>Takes note of the row the app has just left selected.</summary>
    public void StartAt(object row) => _start = row;

    /// <summary>Leaves it to the list again, as when the user goes to another row.</summary>
    public void Forget() => _start = null;

    /// <summary>Selects from the start to where <paramref name="key"/> goes, and leaves the focus there; false when the list does it well alone.</summary>
    public bool TryExtend(VirtualKey key)
    {
        if (_start is null || list.Items.IndexOf(_start) is not (>= 0 and var start))
            return false;
        var from = list.FocusedRow() is { } row ? list.Items.IndexOf(row) : start;
        if (Destination(key, from) is not { } to)
            return false;
        list.DeselectRange(new ItemIndexRange(0, (uint)list.Items.Count));
        list.SelectRange(new ItemIndexRange(Math.Min(start, to), (uint)Math.Abs(to - start) + 1));
        list.FocusRow(list.Items[to], select: false);
        return true;
    }

    /// <summary>Whether <paramref name="key"/> goes to another row.</summary>
    public static bool Moves(VirtualKey key) =>
        key
            is VirtualKey.Up
                or VirtualKey.Down
                or VirtualKey.Home
                or VirtualKey.End
                or VirtualKey.PageUp
                or VirtualKey.PageDown;

    private int? Destination(VirtualKey key, int from)
    {
        var last = list.Items.Count - 1;
        var page = list.ItemsPanelRoot is ItemsStackPanel panel ? Math.Max(1, panel.LastVisibleIndex - panel.FirstVisibleIndex) : 1;
        int? to = key switch
        {
            VirtualKey.Up => from - 1,
            VirtualKey.Down => from + 1,
            VirtualKey.Home => 0,
            VirtualKey.End => last,
            VirtualKey.PageUp => from - page,
            VirtualKey.PageDown => from + page,
            _ => null,
        };
        return to is { } index ? Math.Clamp(index, 0, last) : null;
    }
}
