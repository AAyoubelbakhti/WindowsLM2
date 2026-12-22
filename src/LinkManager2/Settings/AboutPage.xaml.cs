using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LinkManager2.Settings;

/// <summary>The app: its version and updates, who translated it, its shortcuts, privacy policy and licenses.</summary>
public sealed partial class AboutPage : SubPage
{
    private bool _checking;
    private bool _returning;

    public AboutPage()
    {
        InitializeComponent();
        VersionText.Text = Strings.Format("Settings_AboutVersion", App.Version);
        var translators = Strings.Get("translator_credits");
        if (translators.Length == 0)
            return;
        TranslationText.Text = Strings.Format("Settings_AboutTranslation", translators);
        TranslationText.Visibility = Visibility.Visible;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e) => _returning = e.NavigationMode == NavigationMode.Back;

    protected override void FocusOnArrival()
    {
        if (_returning)
            LicensesLink.Focus(FocusState.Programmatic);
        else
            base.FocusOnArrival();
    }

    private async void OnShortcuts(object sender, RoutedEventArgs e) => await App.MainWindow.ShowShortcutsAsync();

    private void OnLicenses(object sender, RoutedEventArgs e) => App.MainWindow.Open(typeof(LicensesPage));

    /// <summary>Looks for an update. The button stays enabled meanwhile, as disabling it would send the focus away.</summary>
    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        if (_checking)
            return;
        _checking = true;
        UpdateBar.Tell(InfoBarSeverity.Informational, Strings.Get("Settings_UpdateChecking"));
        var (status, version) = await UpdateService.CheckAndDownloadAsync();
        _checking = false;
        switch (status)
        {
            case UpdateStatus.UpToDate:
                TellOutcome(UpdateBar, InfoBarSeverity.Success, Strings.Get("Settings_UpdateUpToDate"));
                break;
            case UpdateStatus.NotInstalled:
                TellOutcome(UpdateBar, InfoBarSeverity.Informational, Strings.Get("Settings_UpdateNotInstalled"));
                break;
            case UpdateStatus.Downloaded:
                TellOutcome(UpdateBar, InfoBarSeverity.Success, Strings.Format("Settings_UpdateDownloaded", version));
                await OfferRestartAsync(version);
                break;
            default:
                TellOutcome(UpdateBar, InfoBarSeverity.Error, Strings.Get("Settings_UpdateCheckFailed"));
                break;
        }
    }

    private async Task OfferRestartAsync(string? version)
    {
        var restart = await DialogHelper.ConfirmAsync(
            XamlRoot,
            Strings.Get("Settings_UpdateReadyTitle"),
            Strings.Format("Settings_UpdateReadyBody", version),
            Strings.Get("Settings_UpdateRestart"),
            Strings.Get("Settings_UpdateLater")
        );
        if (!restart)
            return;
        TellOutcome(UpdateBar, InfoBarSeverity.Informational, Strings.Get("Settings_UpdateApplying"));
        if (!await UpdateService.ApplyAndRestartAsync())
            TellOutcome(UpdateBar, InfoBarSeverity.Error, Strings.Get("Settings_UpdateApplyFailed"));
    }
}
