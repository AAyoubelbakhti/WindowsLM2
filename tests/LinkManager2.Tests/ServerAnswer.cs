using Supabase.Postgrest.Exceptions;

namespace LinkManager2.Tests;

/// <summary>Makes the exceptions the database client raises, which only it can fill in.</summary>
internal static class ServerAnswer
{
    public static PostgrestException Of(int status, string? code = null)
    {
        var answer = new PostgrestException($"status {status}");
        Set(answer, nameof(PostgrestException.StatusCode), status);
        if (code is not null)
            Set(answer, nameof(PostgrestException.Content), $$"""{"code":"{{code}}"}""");
        return answer;
    }

    private static void Set(PostgrestException answer, string property, object value) =>
        typeof(PostgrestException).GetProperty(property)!.SetValue(answer, value);
}
