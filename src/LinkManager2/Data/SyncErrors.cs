using System.Net.Sockets;
using System.Text.Json;
using Supabase.Gotrue.Exceptions;
using Supabase.Postgrest.Exceptions;
using SignInReason = Supabase.Gotrue.Exceptions.FailureHint.Reason;

namespace LinkManager2.Data;

/// <summary>What a failed request means for the change that asked for it.</summary>
public enum SyncProblem
{
    /// <summary>The server could not be reached or cannot answer now: the same request may work later.</summary>
    Offline,

    /// <summary>The server does not take the session, which may only need renewing.</summary>
    SessionExpired,

    /// <summary>Another item of the user, archived ones included, already has the title.</summary>
    DuplicateTitle,

    /// <summary>The category or tag it names no longer exists.</summary>
    MissingReference,

    /// <summary>The item it changes no longer exists.</summary>
    ItemGone,

    /// <summary>The server refuses it for good.</summary>
    Rejected,
}

/// <summary>There is no user signed in to act for.</summary>
public sealed class NoSessionException() : InvalidOperationException(Strings.Get("Repo_NoSession"));

/// <summary>The item to change no longer exists on the server.</summary>
public sealed class ItemGoneException() : InvalidOperationException(Strings.Get("Repo_ItemGone"));

/// <summary>Tells what a failed request means, from the exceptions the Supabase client raises.</summary>
public static class SyncErrors
{
    private const int Unauthorized = 401;
    private const int RequestTimeout = 408;
    private const int TooManyRequests = 429;
    private const int ServerErrors = 500;

    /// <summary>The class of the codes for a value over a limit of the database, as a title too long for its index. They come as an error of the server, though trying again never helps.</summary>
    private const string LimitExceeded = "54";
    private const string UniqueViolation = "23505";
    private const string ForeignKeyViolation = "23503";

    public static SyncProblem Of(Exception ex)
    {
        for (var cause = ex; cause is not null; cause = cause.InnerException)
        {
            switch (cause)
            {
                case NoSessionException:
                    return SyncProblem.SessionExpired;
                case ItemGoneException:
                    return SyncProblem.ItemGone;
                case PostgrestException answer:
                    return Of(answer.StatusCode, answer.Content);
                case GotrueException answer:
                    return IsOutOfReach(answer) ? SyncProblem.Offline : SyncProblem.SessionExpired;
                case HttpRequestException { StatusCode: { } status }:
                    return Of((int)status, null);
                case HttpRequestException or TaskCanceledException or SocketException or IOException:
                    return SyncProblem.Offline;
            }
        }
        return SyncProblem.Rejected;
    }

    /// <summary>Whether the sign-in service could not answer, instead of refusing.</summary>
    private static bool IsOutOfReach(GotrueException answer) =>
        answer.StatusCode is RequestTimeout or TooManyRequests or >= ServerErrors
        || answer.Reason
            is SignInReason.Offline
                or SignInReason.NetworkError
                or SignInReason.CloudflareNetworkError;

    /// <summary>What the answer of the database API means; a status of 0 is a request that got none.</summary>
    public static SyncProblem Of(int status, string? content) =>
        status switch
        {
            >= ServerErrors when CodeOf(content)?.StartsWith(LimitExceeded) == true => SyncProblem.Rejected,
            0 or RequestTimeout or TooManyRequests or >= ServerErrors => SyncProblem.Offline,
            Unauthorized => SyncProblem.SessionExpired,
            _ => CodeOf(content) switch
            {
                UniqueViolation => SyncProblem.DuplicateTitle,
                ForeignKeyViolation => SyncProblem.MissingReference,
                _ => SyncProblem.Rejected,
            },
        };

    /// <summary>The Postgres error code in an answer of the database API, if it has one.</summary>
    private static string? CodeOf(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;
        try
        {
            using var answer = JsonDocument.Parse(content);
            return
                answer.RootElement.ValueKind == JsonValueKind.Object
                && answer.RootElement.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                ? code.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
