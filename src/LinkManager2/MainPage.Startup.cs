using System;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Networking.Connectivity;

namespace LinkManager2;

/// <summary>Startup, synchronization, session recovery and update checks.</summary>
public sealed partial class MainPage : Page
{
    private static readonly TimeSpan RemoteChangesPause = TimeSpan.FromMilliseconds(1200);

    /// <summary>How long to wait before trying again when the server could not be asked, though the connection has not changed.</summary>
    private static readonly TimeSpan RetryPause = TimeSpan.FromMinutes(2);

    /// <summary>How old what is shown may be when the user comes back to the window: realtime tells only of the links, not of categories or tags.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _remoteChanges;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _retry;
    /// <summary>How long to wait before looking again for a new version that could not be looked for, or downloaded.</summary>
    private static readonly TimeSpan VersionPause = TimeSpan.FromHours(1);

    private DateTime _syncedAt;
    private DateTime _versionTriedAt;
    private bool _versionChecked;

    /// <summary>What was said when synchronizing failed, until it goes well again.</summary>
    private string? _syncFailure;

    /// <summary>Shows the copy on this device and then what the server has, going to the list unless something else was <paramref name="asked"/> for.</summary>
    private async Task StartAsync(Action? asked)
    {
        await AppState.WaitReadyAsync();
        if (AccountExit.LeaveIfSignedOut())
            return;

        App.State.LoadCached();
        RefreshVisible();
        if (asked is not null)
            asked();
        else if (Visible.Count > 0 && FocusIsLost)
            FocusList();
        SetStatus(Strings.Get("Startup_Loading"));

        var synced = await SyncAsync();
        if (AccountExit.LeaveIfSignedOut())
            return;
        RecoverFocus();
        if (synced)
            SetStatus(App.MainWindow.HotkeyWarning ?? WelcomeText());
        else if (App.MainWindow.HotkeyWarning is { } warning)
            SetStatus($"{_syncFailure} {warning}");
        if (synced)
            await CheckVersionAsync();
    }

    /// <summary>Puts the focus on the list, or on the button to add the first link, unless something of the page or over it has it.</summary>
    public void RecoverFocus()
    {
        if (!FocusIsLost)
            return;
        if (Visible.Count > 0)
            FocusList();
        else
            AddButton.Focus(FocusState.Programmatic);
    }

    /// <summary>Whether the page is on screen, with no menu or dialog over it, and nothing of it has the focus. Where the user has put it is theirs.</summary>
    private bool FocusIsLost =>
        IsLoaded
        && !DialogHelper.IsOpen
        && VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Count == 0
        && !this.HasFocus();

    private static string WelcomeText() =>
        App.State.Items.Count switch
        {
            0 => Strings.Get("Main_EmptyNone"),
            1 => Strings.Format("Startup_ItemCountWithUserOne", App.State.Auth.UserEmail),
            var count => Strings.Format("Startup_ItemCountWithUserMany", count, App.State.Auth.UserEmail),
        };

    /// <summary>
    /// Sends what was waiting, reads everything again and follows the changes of other devices from then on. Without
    /// connection it says so over the copy on this device, only once unless it was <paramref name="asked"/> for, and
    /// tries again in a while; if the session is no longer good it goes to the sign-in. Returns whether it went well.
    /// </summary>
    private async Task<bool> SyncAsync(bool asked = true)
    {
        var known = _syncFailure;
        try
        {
            await App.State.SyncAsync();
            if (AccountExit.LeaveIfSignedOut())
                return false;
            _ = RealtimeSync.StartAsync(OnRemoteChange);
            _syncedAt = DateTime.UtcNow;
            _syncFailure = null;
            return true;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("sync", ex);
            if (AccountExit.LeaveIfSignedOut())
                return false;
            _syncFailure =
                SyncErrors.Of(ex) == SyncProblem.Offline
                    ? Strings.Get("Startup_OfflineShowingCache")
                    : Strings.Format("Main_ReloadError", Failure.Describe(ex));
            if (asked || known is null)
                SetStatus(_syncFailure);
            _retry?.Start();
            return false;
        }
        finally
        {
            _loading = false;
            RefreshVisible();
        }
    }

    /// <summary>Synchronizes without being asked, and says so only if a failure was in sight.</summary>
    private async Task CatchUpAsync()
    {
        if (!App.State.Auth.IsAuthenticated)
            return;
        var failure = _syncFailure;
        if (!await SyncAsync(asked: false))
            return;
        if (failure is not null && StatusText.Text.StartsWith(failure, StringComparison.Ordinal))
            SetStatus(WelcomeText());
        await CheckVersionAsync();
    }

    /// <summary>Synchronizes if what is shown is from a while ago, as when the user comes back to the window.</summary>
    public void SyncIfStale()
    {
        if (DateTime.UtcNow - _syncedAt > StaleAfter)
            SyncSoon();
    }

    /// <summary>Synchronizes once the connection is back, or in a while when the server is what fails, so the changes that wait go on their own.</summary>
    private void WatchNetwork()
    {
        _remoteChanges = DispatcherQueue.CreateTimer();
        _remoteChanges.Interval = RemoteChangesPause;
        _remoteChanges.IsRepeating = false;
        _remoteChanges.Tick += async (_, _) => await CatchUpAsync();
        _retry = DispatcherQueue.CreateTimer();
        _retry.Interval = RetryPause;
        _retry.IsRepeating = false;
        _retry.Tick += (_, _) => SyncSoon();
        App.State.Delayed += () => _retry.Start();
        NetworkInformation.NetworkStatusChanged += _ =>
        {
            if (
                NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel()
                == NetworkConnectivityLevel.InternetAccess
            )
                DispatcherQueue.TryEnqueue(SyncSoon);
        };
    }

    /// <summary>Synchronizes in a moment, once for all the changes that come together, if there is an account to do it for.</summary>
    private void SyncSoon()
    {
        if (_started && App.SupabaseReady && App.State.Auth.IsAuthenticated)
            _remoteChanges?.Start();
    }

    /// <summary>Synchronizes after a change on another device, except the delete of a row the list never had, which realtime sends to every user.</summary>
    private void OnRemoteChange(string? deletedId) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (deletedId is null || App.State.Items.Any(i => i.Id == deletedId))
                SyncSoon();
        });

    /// <summary>Looks for a new version, once per run unless it could not, and then again as it synchronizes after a while.</summary>
    private async Task CheckVersionAsync()
    {
        if (_versionChecked || DateTime.UtcNow - _versionTriedAt < VersionPause)
            return;
        _versionChecked = true;
        _versionTriedAt = DateTime.UtcNow;
        var gate = await VersionGate.CheckAsync(App.Build);
        _versionChecked = gate.UpdateRequired
            ? await ForceUpdateAsync(gate.Message)
            : await OfferUpdateAsync();
    }

    /// <summary>Updates the app, which this version cannot go on without, and returns whether it did.</summary>
    private async Task<bool> ForceUpdateAsync(string? gateMessage)
    {
        while (true)
        {
            App.MainWindow.SetStatus(Strings.Get("Startup_ForcedUpdateDownloading"));
            var (status, _) = await UpdateService.CheckAndDownloadAsync();
            if (status == UpdateStatus.Downloaded)
            {
                await DialogHelper.ClosedAsync();
                App.MainWindow.SetStatus(Strings.Get("Startup_ApplyingUpdate"));
                if (await UpdateService.ApplyAndRestartAsync())
                    return true;
                App.MainWindow.SetStatus(Strings.Get("Startup_ApplyUpdateFailed"));
            }
            await DialogHelper.ClosedAsync();
            var retry = await DialogHelper.ConfirmAsync(
                XamlRoot,
                Strings.Get("Startup_ForcedUpdateTitle"),
                Strings.Format(
                    "Startup_ForcedUpdateBody",
                    gateMessage ?? Strings.Get("Startup_ForcedUpdateDefaultMessage")
                ),
                Strings.Get("Startup_ForcedUpdateRetry"),
                Strings.Get("Common_Close")
            );
            if (retry)
                continue;
            App.MainWindow.SetStatus(Strings.Get("Startup_UpdatePending"));
            return false;
        }
    }

    /// <summary>Downloads the new version, if there is one, and asks whether to restart into it. It comes up while the user is at something else, so Enter leaves it for later. Returns whether the server could tell.</summary>
    private async Task<bool> OfferUpdateAsync()
    {
        var (status, version) = await UpdateService.CheckAndDownloadAsync();
        if (status != UpdateStatus.Downloaded)
            return status != UpdateStatus.Failed;
        await DialogHelper.ClosedAsync();
        var restart = await DialogHelper.ConfirmAsync(
            App.MainWindow.RootFrame.XamlRoot,
            Strings.Get("Startup_UpdateAvailableTitle"),
            Strings.Format("Startup_UpdateAvailableBody", version),
            Strings.Get("Startup_UpdateAvailableRestart"),
            Strings.Get("Startup_UpdateAvailableLater"),
            careful: true
        );
        if (!restart)
            return true;
        App.MainWindow.SetStatus(Strings.Get("Startup_ApplyingUpdate"));
        if (!await UpdateService.ApplyAndRestartAsync())
            App.MainWindow.SetStatus(Strings.Get("Startup_ApplyUpdateFailed"));
        return true;
    }
}
