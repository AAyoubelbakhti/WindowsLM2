using LinkManager2.Data;
using Supabase.Gotrue.Exceptions;
using static Supabase.Gotrue.Exceptions.FailureHint;

namespace LinkManager2;

/// <summary>Says in words of the user's why someone could not come in.</summary>
internal static class SignInFailure
{
    public static string Describe(Exception ex)
    {
        if (ex is not GotrueException failure)
            return Failure.Describe(ex);
        Diagnostics.Log("sign-in", ex);
        return Strings.Get(
            failure.Reason switch
            {
                Reason.UserBadLogin or Reason.UserBadMultiple or Reason.UserNotFound => "Auth_InvalidCredentials",
                Reason.UserBadPassword => "Auth_WeakPassword",
                Reason.UserBadEmailAddress => "Login_InvalidEmail",
                Reason.UserAlreadyRegistered => "Auth_AlreadyRegistered",
                Reason.UserEmailNotConfirmed => "Auth_NotConfirmed",
                Reason.UserTooManyRequests => "Auth_RateLimited",
                Reason.Offline or Reason.NetworkError or Reason.CloudflareNetworkError => "Error_Offline",
                _ => "Error_Unexpected",
            }
        );
    }
}
