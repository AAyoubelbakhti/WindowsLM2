using System;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace LinkManager2.Data;

public enum UpdateStatus
{
    UpToDate,
    Downloaded,
    NotInstalled,
    Failed,
}

public static class UpdateService
{
    private const string FeedUrl = "https://updates.aelbak.dev/linkmanager/win";

    private static UpdateManager Manager() => new(new SimpleWebSource(FeedUrl));

    private static UpdateManager? _pendingManager;
    private static UpdateInfo? _pendingInfo;

    private static Task<(UpdateStatus Status, string? Version)>? _checking;

    /// <summary>Looks for an update and downloads it. Only one can be downloaded at a time, so whoever asks meanwhile is told how that one ends.</summary>
    public static Task<(UpdateStatus Status, string? Version)> CheckAndDownloadAsync()
    {
        if (_checking is not { IsCompleted: false })
            _checking = DownloadLatestAsync();
        return _checking;
    }

    private static async Task<(UpdateStatus Status, string? Version)> DownloadLatestAsync()
    {
        try
        {
            var mgr = Manager();
            if (!mgr.IsInstalled)
                return (UpdateStatus.NotInstalled, null);

            var info = await mgr.CheckForUpdatesAsync();
            if (info is null)
                return (UpdateStatus.UpToDate, null);

            await mgr.DownloadUpdatesAsync(info);
            _pendingManager = mgr;
            _pendingInfo = info;
            var version = info.TargetFullRelease.Version.ToString();
            Notifications.Show(
                Strings.Get("Update_DownloadedTitle"),
                Strings.Format("Update_DownloadedBody", version)
            );
            return (UpdateStatus.Downloaded, version);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("update check", ex);
            return (UpdateStatus.Failed, null);
        }
    }

    /// <summary>Applies the update a previous run downloaded, if there is one, and starts again with <paramref name="args"/>. Only the one instance open may ask, as it closes any other.</summary>
    public static void ApplyDownloaded(string[] args)
    {
        try
        {
            var manager = Manager();
            if (manager.UpdatePendingRestart is { } downloaded)
                manager.ApplyUpdatesAndRestart(downloaded, args);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("update apply on start", ex);
        }
    }

    public static async Task<bool> ApplyAndRestartAsync()
    {
        try
        {
            var mgr = _pendingManager ?? Manager();
            var info = _pendingInfo ?? await mgr.CheckForUpdatesAsync();
            if (info is null)
                return false;
            if (_pendingInfo is null)
                await mgr.DownloadUpdatesAsync(info);
            mgr.ApplyUpdatesAndRestart(info);
            return true;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("update apply", ex);
            return false;
        }
    }
}
