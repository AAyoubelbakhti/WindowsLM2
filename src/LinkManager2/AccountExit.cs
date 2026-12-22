using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;

namespace LinkManager2;

/// <summary>The ways out of an account on this device.</summary>
internal static class AccountExit
{
    private static bool _asking;

    /// <summary>Signs out, after sending what was waiting; if something still cannot go, the user decides whether to lose it.</summary>
    public static async Task SignOutAsync(XamlRoot root)
    {
        if (_asking)
            return;
        _asking = true;
        try
        {
            App.MainWindow.SetStatus(Strings.Get("SignOut_Working"));
            await SendWaitingAsync();
            if (App.State.PendingCount is var waiting and > 0 && !await AcceptsLosingAsync(root, waiting))
                App.MainWindow.SetStatus(Strings.Get("SignOut_Cancelled"));
            else
                await LeaveAsync();
        }
        catch (Exception ex)
        {
            App.MainWindow.SetStatus(Failure.DescribeLocal(ex));
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>Sends what waits. If it fails even to try, what is left is asked about as if there were no connection.</summary>
    private static async Task SendWaitingAsync()
    {
        try
        {
            await App.State.SendWaitingAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("send before sign-out", ex);
        }
    }

    private static Task<bool> AcceptsLosingAsync(XamlRoot root, int changes) =>
        DialogHelper.ConfirmAsync(
            root,
            Strings.Get("SignOut_PendingTitle"),
            Strings.Count("SignOut_PendingOne", "SignOut_PendingMany", changes),
            Strings.Get("SignOut_PendingConfirm"),
            losesData: true
        );

    /// <summary>
    /// Goes to the sign-in, saying why, if the server has ended the session, and returns whether there is none. What
    /// was not sent yet waits on this device for the account to come back. An open dialog is left to close first. A
    /// notification says it too when the user is not in the window, and in the tray the icon stays, as the only way to it.
    /// </summary>
    public static bool LeaveIfSignedOut()
    {
        if (App.State.Leaving)
            return true;
        if (App.State.Auth.IsAuthenticated)
            return false;
        if (App.MainWindow.RootFrame.Content is LoginPage)
            return true;
        if (DialogHelper.IsOpen)
        {
            DialogHelper.AfterClosing(() => LeaveIfSignedOut());
            return true;
        }
        _ = RealtimeSync.StopAsync();
        App.State.Clear();
        if (App.MainWindow.AppWindow.IsVisible)
            App.MainWindow.UninstallSystemHooks();
        if (!App.MainWindow.IsActive)
            Notifications.Show(Strings.Get("Window_Title"), Strings.Get("Startup_SessionExpired"));
        App.MainWindow.NavigateTo(typeof(LoginPage));
        App.MainWindow.SetStatus(Strings.Get("Startup_SessionExpired"));
        return true;
    }

    /// <summary>Forgets the account, signed out or deleted, and goes to the sign-in.</summary>
    public static async Task LeaveAsync()
    {
        App.MainWindow.UninstallSystemHooks();
        await App.State.LeaveAsync();
        App.MainWindow.NavigateTo(typeof(LoginPage));
    }
}
