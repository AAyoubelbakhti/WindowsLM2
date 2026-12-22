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

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _remoteChanges;

    /// <summary>What was said the last time synchronizing failed.</summary>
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
        if (!synced)
            return;
        SetStatus(App.MainWindow.HotkeyWarning ?? WelcomeText());
        await RunStartupChecksAsync();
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
    /// connection it says so over the copy on this device; if the session is no longer good it goes to the sign-in.
    /// Returns whether it went well.
    /// </summary>
    private async Task<bool> SyncAsync()
    {
        try
        {
            await App.State.SyncAsync();
            if (AccountExit.LeaveIfSignedOut())
                return false;
            _ = RealtimeSync.StartAsync(OnRemoteChange);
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
            SetStatus(_syncFailure);
            return false;
        }
        finally
        {
            _loading = false;
            RefreshVisible();
        }
    }

    /// <summary>Synchronizes once the connection is back, so the changes made without it go on their own.</summary>
    private void WatchNetwork()
    {
        _remoteChanges = DispatcherQueue.CreateTimer();
        _remoteChanges.Interval = RemoteChangesPause;
        _remoteChanges.IsRepeating = false;
        _remoteChanges.Tick += async (_, _) =>
        {
            if (App.State.Auth.IsAuthenticated && await SyncAsync() && StatusText.Text == _syncFailure)
                SetStatus(WelcomeText());
        };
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

    private async Task RunStartupChecksAsync()
    {
        var gate = await VersionGate.CheckAsync(App.Build);
        if (gate.UpdateRequired)
            await ForceUpdateAsync(gate.Message);
        else
            await CheckForUpdatesAsync();
    }

    private async Task ForceUpdateAsync(string? gateMessage)
    {
        while (true)
        {
            App.MainWindow.SetStatus(Strings.Get("Startup_ForcedUpdateDownloading"));
            var (status, _) = await UpdateService.CheckAndDownloadAsync();
            if (status == UpdateStatus.Downloaded)
            {
                App.MainWindow.SetStatus(Strings.Get("Startup_ApplyingUpdate"));
                if (await UpdateService.ApplyAndRestartAsync())
                    return;
                App.MainWindow.SetStatus(Strings.Get("Startup_ApplyUpdateFailed"));
            }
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
            return;
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        var (status, version) = await UpdateService.CheckAndDownloadAsync();
        if (status != UpdateStatus.Downloaded)
            return;
        var restart = await DialogHelper.ConfirmAsync(
            App.MainWindow.RootFrame.XamlRoot,
            Strings.Get("Startup_UpdateAvailableTitle"),
            Strings.Format("Startup_UpdateAvailableBody", version),
            Strings.Get("Startup_UpdateAvailableRestart"),
            Strings.Get("Startup_UpdateAvailableLater")
        );
        if (!restart)
            return;
        App.MainWindow.SetStatus(Strings.Get("Startup_ApplyingUpdate"));
        if (!await UpdateService.ApplyAndRestartAsync())
            App.MainWindow.SetStatus(Strings.Get("Startup_ApplyUpdateFailed"));
    }
}
