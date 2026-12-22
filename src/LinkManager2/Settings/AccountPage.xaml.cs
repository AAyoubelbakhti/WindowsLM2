using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Settings;

/// <summary>The account: its name, how to manage it, sign out of it or delete it.</summary>
public sealed partial class AccountPage : SubPage
{
    public AccountPage()
    {
        InitializeComponent();
        EmailText.Text = App.State.Auth.UserEmail ?? string.Empty;
        DisplayNameBox.OnEnter(async () => await SaveNameAsync());
        Loaded += async (_, _) => await ShowNameAsync();
    }

    private async Task ShowNameAsync()
    {
        try
        {
            var profile = await App.State.AskAsync(r => r.GetProfileAsync());
            if (DisplayNameBox.Text.Length == 0)
                DisplayNameBox.Text = profile?.DisplayName ?? string.Empty;
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
    }

    private async void OnSaveName(object sender, RoutedEventArgs e) => await SaveNameAsync();

    private async Task SaveNameAsync()
    {
        if (DisplayNameBox.TakeName(StatusBar) is not { } name)
            return;
        try
        {
            await App.State.AskAsync(r => r.UpdateDisplayNameAsync(name));
            TellOutcome(StatusBar, InfoBarSeverity.Success, Strings.Get("Settings_NameSaved"));
        }
        catch (Exception ex)
        {
            TellOutcome(StatusBar, InfoBarSeverity.Error, Strings.Format("Settings_NotSaved", Failure.Describe(ex)));
        }
    }

    private async void OnSignOut(object sender, RoutedEventArgs e) => await AccountExit.SignOutAsync(XamlRoot);

    private async void OnDeleteAccount(object sender, RoutedEventArgs e)
    {
        var confirmed = await DialogHelper.ConfirmAsync(
            XamlRoot,
            Strings.Get("Settings_DeleteDialogTitle"),
            Strings.Get("Settings_DeleteDialogBody"),
            Strings.Get("Settings_DeleteDialogConfirm"),
            losesData: true
        );
        if (!confirmed)
            return;
        StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("Settings_Deleting"));
        try
        {
            await App.State.AskWebAsync(async session =>
            {
                await WebApi.DeleteAccountAsync(session);
                return true;
            });
            await AccountExit.LeaveAsync();
            App.MainWindow.SetStatus(Strings.Get("Settings_Deleted"));
        }
        catch (Exception ex)
        {
            TellOutcome(StatusBar, InfoBarSeverity.Error, Strings.Format("Settings_DeleteFailed", Failure.Describe(ex)));
        }
    }
}
