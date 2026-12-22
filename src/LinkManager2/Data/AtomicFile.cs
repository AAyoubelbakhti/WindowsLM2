namespace LinkManager2.Data;

/// <summary>Writes files whole or not at all, so a cut in the middle leaves the earlier one.</summary>
internal static class AtomicFile
{
    public static void WriteText(string path, string text) =>
        Replace(path, temporary => File.WriteAllText(temporary, text));

    public static void WriteBytes(string path, byte[] bytes) =>
        Replace(path, temporary => File.WriteAllBytes(temporary, bytes));

    private static void Replace(string path, Action<string> write)
    {
        var temporary = path + ".tmp";
        write(temporary);
        File.Move(temporary, path, overwrite: true);
    }
}
