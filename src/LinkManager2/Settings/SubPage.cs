using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace LinkManager2.Settings;

/// <summary>A page opened over another: it starts on its title, and Escape or its back button return to where it was opened from.</summary>
public partial class SubPage : Page
{
    public SubPage()
    {
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += OnEscape;
        KeyboardAccelerators.Add(escape);
        Loaded += (_, _) => FocusOnArrival();
    }

    /// <summary>Puts the focus where the page starts: on its title, unless it has a better place.</summary>
    protected virtual void FocusOnArrival() =>
        (FindName("PageTitle") as TextBlock)?.Focus(FocusState.Programmatic);

    /// <summary>Says how something ended in <paramref name="bar"/> or, once the user has left the page, wherever they are.</summary>
    protected void TellOutcome(InfoBar bar, InfoBarSeverity severity, string text)
    {
        if (IsLoaded)
            bar.Tell(severity, text);
        else
            App.MainWindow.SetStatus(text);
    }

    /// <summary>Whether Escape means something else on the page now, as leaving a capture.</summary>
    protected virtual bool TakesEscape() => false;

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (Dialogs.DialogHelper.IsOpen)
            return;
        args.Handled = true;
        if (!TakesEscape())
            App.MainWindow.GoBack();
    }

    protected void OnBack(object sender, RoutedEventArgs e) => App.MainWindow.GoBack();
}
