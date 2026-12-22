using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LinkManager2.Data;

/// <summary>Signs in through the browser: it opens the web of LinkManager, waits for it to come back to this device alone, and takes the session with a code that only works with the secret kept here.</summary>
internal static class OAuthListener
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    public static async Task<bool> RunWebAssistedAsync(
        AuthService auth,
        string provider,
        CancellationToken ct = default
    )
    {
        var port = GetFreePort();
        var redirect = $"http://127.0.0.1:{port}/auth-callback";

        using var listener = new HttpListener { IgnoreWriteExceptions = true };
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var state = Convert.ToHexString(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)
        );
        var (verifier, challenge) = Pkce.Create();
        var bridge =
            "https://lm.aelbak.dev/auth/app-login"
            + $"?provider={Uri.EscapeDataString(provider)}"
            + $"&redirect={Uri.EscapeDataString(redirect)}"
            + $"&state={Uri.EscapeDataString(state)}"
            + $"&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256";

        try
        {
            Process.Start(new ProcessStartInfo { FileName = bridge, UseShellExecute = true });
        }
        catch
        {
            listener.Stop();
            throw;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(Timeout);

        if (await WaitForCallbackAsync(listener, linkedCts.Token) is not { } ctx)
            return false;

        var appCode = ctx.Request.QueryString["code"];
        var returnedState = ctx.Request.QueryString["state"];
        var error =
            ctx.Request.QueryString["error_description"] ?? ctx.Request.QueryString["error"];

        var stateOk =
            !string.IsNullOrEmpty(returnedState)
            && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(returnedState),
                Encoding.UTF8.GetBytes(state)
            );

        var ok = stateOk && string.IsNullOrEmpty(error) && !string.IsNullOrEmpty(appCode);
        await WriteHtmlAsync(
            ctx,
            ok
                ? Strings.Get("OAuth_SignedIn")
                : Strings.Format("OAuth_Error", error ?? Strings.Get("OAuth_NoSession"))
        );
        listener.Stop();

        if (!ok)
            return false;

        var (access, refresh) = await ExchangeAppCodeAsync(appCode!, verifier, ct);
        if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh))
            return false;
        await auth.SetSessionFromTokensAsync(access!, refresh!);
        return auth.IsAuthenticated;
    }

    /// <summary>The browser coming back, or null once <paramref name="ct"/> says to stop waiting for it.</summary>
    private static async Task<HttpListenerContext?> WaitForCallbackAsync(HttpListener listener, CancellationToken ct)
    {
        using var stop = ct.Register(listener.Stop);
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return null;
            }
            if (context.Request is { HttpMethod: "GET", Url.AbsolutePath: "/auth-callback" })
                return context;
            context.Response.StatusCode = (int)HttpStatusCode.NotFound;
            context.Response.Close();
        }
    }

    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private static async Task<(string? Access, string? Refresh)> ExchangeAppCodeAsync(
        string code,
        string codeVerifier,
        CancellationToken ct
    )
    {
        try
        {
            using var req = new HttpRequestMessage(
                HttpMethod.Post,
                "https://lm.aelbak.dev/api/app-session"
            )
            {
                Content = JsonContent.Create(new { code, code_verifier = codeVerifier }),
            };
            var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                return (null, null);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            string? Get(string k) =>
                root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()
                    : null;
            return (Get("access_token"), Get("refresh_token"));
        }
        catch
        {
            return (null, null);
        }
    }

    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static async Task WriteHtmlAsync(HttpListenerContext ctx, string message)
    {
        var html = $$"""
            <!doctype html>
            <html lang="{{Strings.Get(
                "OAuth_HtmlLang"
            )}}"><head><meta charset="utf-8"><title>LinkManager</title>
            <style>body{font-family:system-ui;padding:32px;max-width:520px;margin:auto}
            h1{margin-top:0}p{font-size:16px;line-height:1.5}</style></head>
            <body>
              <h1>LinkManager</h1>
              <p>{{WebUtility.HtmlEncode(message)}}</p>
            </body></html>
            """;
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, CancellationToken.None);
        ctx.Response.OutputStream.Close();
    }
}
