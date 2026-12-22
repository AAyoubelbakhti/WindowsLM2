using System;
using System.Threading;
using System.Threading.Tasks;
using Supabase.Realtime;
using Supabase.Realtime.PostgresChanges;

namespace LinkManager2.Data;

/// <summary>
/// Follows the changes other devices make to the items. StopAsync() tears down the current channel so a fresh
/// StartAsync after a new login re-subscribes against the new session.
/// The client runs with AutoConnectRealtime=false, so the socket is connected here, after
/// authentication, rather than eagerly at bootstrap.
/// </summary>
internal static class RealtimeSync
{
    private static readonly SemaphoreSlim _gate = new(1, 1);
    private static RealtimeChannel? _channel;
    private static Action<string?>? _changed;
    private static bool _watchesSocket;

    /// <summary>
    /// Calls <paramref name="changed"/> from now on with the id of each row deleted, and with null after any other
    /// change or once the connection is back, as what changed meanwhile is not told. Repeated calls never open a
    /// second channel; if subscribing fails, the partial channel is torn down so a later call can try again.
    /// </summary>
    public static async Task StartAsync(Action<string?> changed)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _changed = changed;
            if (_channel is not null)
                return;
            var realtime = SupabaseClientHolder.Client.Realtime;
            if (!_watchesSocket)
            {
                realtime.AddStateChangedHandler(OnSocketState);
                _watchesSocket = true;
            }
            RealtimeChannel? channel = null;
            try
            {
                await realtime.ConnectAsync().ConfigureAwait(false);
                channel = realtime.Channel("items");
                channel.OnPostgresChange(
                    (_, change) => _changed?.Invoke(DeletedItemId(change)),
                    PostgresChangesOptions.ListenType.All,
                    new PostgresChangesFilter { Table = "items" }
                );
                await channel.Subscribe().ConfigureAwait(false);
                _channel = channel;
            }
            catch (Exception ex)
            {
                Diagnostics.Log("realtime start", ex);
                Unsubscribe(channel);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void OnSocketState(object sender, Constants.SocketState state)
    {
        if (state == Constants.SocketState.Reconnect)
            _changed?.Invoke(null);
    }

    /// <summary>
    /// Realtime cannot check row level security on a row that no longer exists, so every
    /// subscriber receives every user's deletes with the primary key alone; the id lets the caller
    /// ignore the ones for rows it never had.
    /// </summary>
    private static string? DeletedItemId(PostgresChangesResponse change) =>
        change.Payload?.Data?.Type == Constants.EventType.Delete
            ? change.OldModel<Item>()?.Id
            : null;

    public static async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _changed = null;
            Unsubscribe(_channel);
            _channel = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void Unsubscribe(RealtimeChannel? channel)
    {
        try
        {
            channel?.Unsubscribe();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("realtime unsubscribe", ex);
        }
    }
}
