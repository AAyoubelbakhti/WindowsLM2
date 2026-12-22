using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

internal static class DialogHelper
{
    /// <summary>Whether a dialog is open, which leaves what is behind it without shortcuts.</summary>
    public static bool IsOpen { get; private set; }

    private static Action? _afterClosing;

    /// <summary>Shows the dialog, unless there is one already, which is as if the user had left it.</summary>
    public static async Task<ContentDialogResult> ShowGuardedAsync(this ContentDialog dialog)
    {
        if (IsOpen)
            return ContentDialogResult.None;
        IsOpen = true;
        try
        {
            dialog.FlowDirection = AppLanguage.Direction;
            dialog.XamlRoot ??= App.MainWindow.RootFrame.XamlRoot;
            dialog.RequestedTheme = App.MainWindow.RootFrame.ActualTheme;
            return await dialog.ShowAsync();
        }
        finally
        {
            IsOpen = false;
            if (_afterClosing is { } action)
                dialog.DispatcherQueue.TryEnqueue(() => action());
            _afterClosing = null;
        }
    }

    /// <summary>Runs <paramref name="action"/> once the dialog that is open closes and whoever opened it has gone on.</summary>
    public static void AfterClosing(Action action) => _afterClosing = action;

    /// <summary>Asks before doing something. Enter does it, unless it <paramref name="losesData"/> for good, when Enter leaves it.</summary>
    public static async Task<bool> ConfirmAsync(
        XamlRoot? root,
        string title,
        string message,
        string? primary = null,
        string? cancel = null,
        bool losesData = false
    )
    {
        primary ??= Strings.Get("Common_Accept");
        cancel ??= Strings.Get("Common_Cancel");
        var dlg = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = message,
            PrimaryButtonText = primary,
            CloseButtonText = cancel,
            DefaultButton = losesData ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        return await dlg.ShowGuardedAsync() == ContentDialogResult.Primary;
    }

    public static Task InfoAsync(XamlRoot root, string title, string message)
    {
        var dlg = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = message,
            CloseButtonText = Strings.Get("Common_Close"),
        };
        return dlg.ShowGuardedAsync();
    }
}
