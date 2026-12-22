using Supabase;
using Supabase.Core.Interfaces;

namespace LinkManager2.Data;

public static class SupabaseClientHolder
{
    private static Client? _client;
    private static string? _url;
    private static string? _anonKey;
    private static Task? _initTask;

    public static Client Client => _client ?? throw NotInit();
    public static string SupabaseUrl => _url ?? throw NotInit();
    public static string AnonKey => _anonKey ?? throw NotInit();

    /// <summary>How long a request to the database waits: the server itself gives up before.</summary>
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(30);

    public static void Init(string url, string anonKey)
    {
        if (_client is not null)
            return;
        _url = url;
        _anonKey = anonKey;

        _client = new Client(
            url,
            anonKey,
            new SupabaseOptions
            {
                AutoConnectRealtime = false,
                AutoRefreshToken = true,
                PostgrestTimeout = AnswerTimeout,
            }
        );
        _client.Auth.SetPersistence(new LocalFileSessionHandler());
        UseApiKeyOnlyRealtimeHandshake(_client);
        _initTask = Task.Run(() => InitializeAsync(_client));
    }

    /// <summary>
    /// Sends the realtime websocket handshake with the apikey alone, as browsers do. The user's
    /// token travels in the channel join instead, which the client keeps current on every refresh,
    /// so a session token in the Authorization header can no longer fail the connection with 401.
    /// </summary>
    private static void UseApiKeyOnlyRealtimeHandshake(Client c)
    {
        var realtime = (IGettableHeaders)c.Realtime;
        var sdkHeaders = realtime.GetHeaders;
        realtime.GetHeaders = () =>
        {
            var headers = new Dictionary<string, string>(
                sdkHeaders?.Invoke() ?? new Dictionary<string, string>(),
                StringComparer.OrdinalIgnoreCase
            );
            headers.Remove("Authorization");
            return headers;
        };
    }

    public static Task Ready => _initTask ?? throw NotInit();

    /// <summary>Loads the session kept on this device and renews it. The client itself drops one the server refuses for good and keeps it on any other failure.</summary>
    private static async Task InitializeAsync(Client c)
    {
        try
        {
            await c.InitializeAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("supabase init", ex);
        }
    }

    /// <summary>Best-effort teardown on app exit; each step is guarded so a failing disconnect can't
    /// block the others or the shutdown path.</summary>
    public static void Shutdown()
    {
        var c = _client;
        if (c is null)
            return;
        try
        {
            c.Realtime.Disconnect();
        }
        catch { }
        try
        {
            c.Auth.Shutdown();
        }
        catch { }
    }

    private static InvalidOperationException NotInit() => new("Supabase not initialised.");
}
