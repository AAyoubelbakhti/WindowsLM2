namespace LinkManager2.Data;

/// <summary>
/// Where the app keeps what is of the user on this device. It is out of the folder of the program, where versions up to
/// 1.10.2 had it, as running the installer again replaces that one whole.
/// </summary>
internal static class DataFolder
{
    private const string Publisher = "aelbak";
    private const string Name = "LinkManager";

    /// <summary>What the program folder has of the app itself, and not of the user.</summary>
    private const string ProgramFiles = "*.exe";

    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The folder, made if missing: the earlier one while what is in it could not be moved.</summary>
    public static string Path => PathIn(Local);

    /// <summary>Moves what earlier versions kept, which only the instance that stays open may do.</summary>
    public static void Migrate()
    {
        try
        {
            MigrateIn(Local);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("move the data folder", ex);
        }
    }

    /// <summary>Deletes it with all it has, as when the app is uninstalled.</summary>
    public static void Delete()
    {
        var folder = Current(Local);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    internal static string PathIn(string root)
    {
        var folder = Directory.Exists(Current(root)) || KeptIn(Earlier(root)).Count == 0 ? Current(root) : Earlier(root);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Copies everything aside first, so that a failure halfway leaves the earlier folder as the good one.</summary>
    internal static void MigrateIn(string root)
    {
        var target = Current(root);
        var kept = KeptIn(Earlier(root));
        if (kept.Count == 0 || Directory.Exists(target))
            return;
        var partial = $"{target}.new";
        if (Directory.Exists(partial))
            Directory.Delete(partial, recursive: true);
        Directory.CreateDirectory(partial);
        foreach (var file in kept)
            File.Copy(file, System.IO.Path.Combine(partial, System.IO.Path.GetFileName(file)));
        Directory.Move(partial, target);
        foreach (var file in kept)
            File.Delete(file);
    }

    private static string Current(string root) => System.IO.Path.Combine(root, Publisher, Name);

    private static string Earlier(string root) => System.IO.Path.Combine(root, Name);

    private static List<string> KeptIn(string folder) =>
        Directory.Exists(folder)
            ? [.. Directory.GetFiles(folder).Except(Directory.GetFiles(folder, ProgramFiles))]
            : [];
}
