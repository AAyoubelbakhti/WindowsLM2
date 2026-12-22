using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Supabase.Gotrue;

namespace LinkManager2.Data;

public sealed class AuthService
{
    private const string Site = "linkmanager-windows";

    private readonly Supabase.Client _client = SupabaseClientHolder.Client;

    /// <summary>Raised when the session ends, also when the client gives it up on its own because the server does not renew it; from any thread.</summary>
    public event Action? SignedOut;

    public AuthService() =>
        _client.Auth.AddStateChangedListener(
            (_, state) =>
            {
                if (state == Constants.AuthState.SignedOut)
                    SignedOut?.Invoke();
            }
        );

    public Session? CurrentSession => _client.Auth.CurrentSession;
    public User? CurrentUser => _client.Auth.CurrentUser;
    public string? UserEmail => CurrentUser?.Email;
    public bool IsAuthenticated => CurrentSession is not null && CurrentUser is not null;

    public async Task SignInWithEmailAsync(string email, string password)
    {
        var session = await _client.Auth.SignIn(email, password);
        if (session is null)
            throw new NoSessionException();
        _ = NoteLoginAsync();
    }

    public async Task SignUpWithEmailAsync(string email, string password)
    {
        await _client.Auth.SignUpAsync(Constants.SignUpType.Email, email, password);
        if (IsAuthenticated)
            _ = NoteLoginAsync();
    }

    /// <summary>Signs out on this device alone; the user's other sessions stay open.</summary>
    public Task SignOutAsync() => _client.Auth.SignOut(Constants.SignOutScope.Local);

    public Task SendPasswordResetEmailAsync(string email) =>
        _client.Auth.ResetPasswordForEmail(email);

    public async Task SetSessionFromTokensAsync(string accessToken, string refreshToken)
    {
        await _client.Auth.SetSession(accessToken, refreshToken);
        _ = NoteLoginAsync();
    }

    /// <summary>
    /// Tells the server that the session just started comes from this app, so the admin panel can tell it from the
    /// other ways in and close its sessions. Callers do not wait for it: a slow or failed note must not hold a sign-in.
    /// </summary>
    private async Task NoteLoginAsync()
    {
        try
        {
            await _client.Rpc(
                "note_login",
                new Dictionary<string, object>
                {
                    ["p_site"] = Site,
                    ["p_user_agent"] = $"LinkManager Windows {App.Version}",
                }
            );
        }
        catch (Exception ex)
        {
            Diagnostics.Log("note-login", ex);
        }
    }

    /// <summary>Tells the server that the app is in use today by this account. A failure only costs the note.</summary>
    public async Task NoteVisitAsync()
    {
        try
        {
            await _client.Rpc(
                "note_site_visit",
                new Dictionary<string, object> { ["p_site"] = Site }
            );
        }
        catch (Exception ex)
        {
            Diagnostics.Log("note-visit", ex);
        }
    }

    /// <summary>Renews the session, and says whether there is one the server will take. If the server cannot be reached that is thrown, as the session may still be good.</summary>
    public async Task<bool> TryRefreshSessionAsync()
    {
        try
        {
            await _client.Auth.RefreshSession();
            return CurrentSession is not null;
        }
        catch (Exception ex) when (SyncErrors.Of(ex) != SyncProblem.Offline)
        {
            Diagnostics.Log("refresh-session", ex);
            return false;
        }
    }
}
