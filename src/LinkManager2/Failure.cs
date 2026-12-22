using System.ComponentModel;
using LinkManager2.Data;
using Microsoft.Data.Sqlite;

namespace LinkManager2;

/// <summary>Says a failure in words of the user's: what happened and what it means, not how the app is made.</summary>
internal static class Failure
{
    /// <summary>The errors Windows gives when what is to be opened is not there.</summary>
    private const int FileNotFound = 2;
    private const int PathNotFound = 3;

    /// <summary>What to say when something of this device alone fails, as writing a file.</summary>
    public static string DescribeLocal(Exception ex)
    {
        Diagnostics.Log("told to the user", ex);
        return Strings.Get(
            ex is IOException or UnauthorizedAccessException or SqliteException ? "Error_Disk" : "Error_Unexpected"
        );
    }

    /// <summary>
    /// What to say of <paramref name="ex"/>, with the text <paramref name="takenKey"/> for a title or name already taken and
    /// <paramref name="missingKey"/> for what it names and no longer exists.
    /// </summary>
    public static string Describe(
        Exception ex,
        string takenKey = "Error_TitleTaken",
        string missingKey = "Error_CategoryGone"
    )
    {
        Diagnostics.Log("told to the user", ex);
        return SyncErrors.Of(ex) switch
        {
            SyncProblem.Offline => Strings.Get("Error_Offline"),
            SyncProblem.SessionExpired => Strings.Get("Error_Session"),
            SyncProblem.DuplicateTitle => Strings.Get(takenKey),
            SyncProblem.MissingReference => Strings.Get(missingKey),
            SyncProblem.ItemGone => Strings.Get("Repo_ItemGone"),
            _ => ex switch
            {
                UserMessageException => ex.Message,
                SqliteException => Strings.Get("Error_Disk"),
                Win32Exception { NativeErrorCode: FileNotFound or PathNotFound } => Strings.Get("Error_PathGone"),
                _ => Strings.Get("Error_Unexpected"),
            },
        };
    }
}
