using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace LinkManager2;

/// <summary>What the boxes to write a name in do.</summary>
internal static class NameBox
{
    /// <summary>The name written in <paramref name="box"/>, or null when there is none, which it says in <paramref name="status"/>.</summary>
    public static string? TakeName(this TextBox box, InfoBar status)
    {
        if (box.Text.Trim() is { Length: > 0 } name)
            return name;
        status.Tell(InfoBarSeverity.Warning, Strings.Get("Dialog_NameRequired"));
        box.Focus(FocusState.Programmatic);
        return null;
    }

    /// <summary>Has Enter in the box do what the button beside it does, instead of what the dialog around it would.</summary>
    public static void OnEnter(this Control box, Action act) =>
        box.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter)
                return;
            e.Handled = true;
            act();
        };
}
