using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace LinkManager2;

/// <summary>Finds and moves the keyboard focus, which a screen reader follows, unlike the selection alone.</summary>
internal static class ListFocus
{
    /// <summary>
    /// Puts the focus on <paramref name="row"/> and, unless <paramref name="select"/> says not to, selects it. It lays
    /// the list out first, as a row out of sight has no element to focus until then.
    /// </summary>
    public static void FocusRow(this ListView list, object row, bool select = true)
    {
        if (select && list.SelectionMode != ListViewSelectionMode.None)
            list.SelectedItem = row;
        list.ScrollIntoView(row);
        list.UpdateLayout();
        (list.ContainerFromItem(row) as Control)?.Focus(FocusState.Keyboard);
    }

    /// <summary>Takes <paramref name="row"/> out of <paramref name="rows"/>, those of the list, and leaves the focus on the one that takes its place. With none left, it goes on its own to the next control, as those that act on a row are disabled.</summary>
    public static void TakeOut<T>(this ListView list, ObservableCollection<T> rows, T row)
        where T : class
    {
        var at = rows.IndexOf(row);
        rows.Remove(row);
        if (rows.Count > 0)
            list.FocusRow(rows[Math.Min(at, rows.Count - 1)]);
    }

    /// <summary>Whether the focus is on the element or on something inside it.</summary>
    public static bool HasFocus(this UIElement element)
    {
        if (element.XamlRoot is not { } root)
            return false;
        var focused = FocusManager.GetFocusedElement(root) as DependencyObject;
        while (focused is not null && focused != element)
            focused = VisualTreeHelper.GetParent(focused);
        return focused is not null;
    }

    /// <summary>The row with the focus, or null when it is elsewhere.</summary>
    public static object? FocusedRow(this ListView list) =>
        list.XamlRoot is { } root && FocusManager.GetFocusedElement(root) is ListViewItem container
            ? list.ItemFromContainer(container)
            : null;
}
