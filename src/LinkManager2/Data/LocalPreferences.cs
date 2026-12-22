using System.Text.Json;

namespace LinkManager2.Data;

public sealed class LocalPreferences
{
    public bool MicaBackdrop { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool GlobalHotkeyEnabled { get; set; } = true;
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Preferred UI theme: "system" (follow Windows), "light", or "dark".</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Preferred UI language: "" (follow Windows), "es-ES" or "en-US". It applies from the next start.</summary>
    public string Language { get; set; } = "";

    /// <summary>The global shortcut, as Windows numbers it: Ctrl and Shift with L until the user chooses another.</summary>
    public uint HotkeyModifiers { get; set; } = 0x0002 | 0x0004;
    public uint HotkeyVirtualKey { get; set; } = 'L';
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }

    /// <summary>This device's data folder, created if missing.</summary>
    public static string Folder
    {
        get
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LinkManager"
            );
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string Path => System.IO.Path.Combine(Folder, "preferences.json");

    /// <summary>
    /// The id of this device for <paramref name="userId"/>, made the first time: the server takes each id from the one
    /// account that registered it. The first account to ask keeps the id earlier versions shared among all.
    /// </summary>
    public static string DeviceIdFor(string userId)
    {
        var own = System.IO.Path.Combine(Folder, $"device_id-{userId}");
        if (ReadId(own) is { } known)
            return known;
        var shared = System.IO.Path.Combine(Folder, "device_id");
        var id = ReadId(shared) ?? Guid.NewGuid().ToString();
        AtomicFile.WriteText(own, id);
        File.Delete(shared);
        return id;
    }

    /// <summary>The id a file has, or null when there is none in it.</summary>
    private static string? ReadId(string file) =>
        File.Exists(file) && Guid.TryParse(File.ReadAllText(file), out var id) ? id.ToString() : null;

    public static LocalPreferences Load()
    {
        try
        {
            if (!File.Exists(Path))
                return new LocalPreferences();
            var text = File.ReadAllText(Path);
            return JsonSerializer.Deserialize<LocalPreferences>(text) ?? new LocalPreferences();
        }
        catch
        {
            return new LocalPreferences();
        }
    }

    /// <summary>Keeps the preferences on this device; a failure is the caller's to tell.</summary>
    public void Save() => AtomicFile.WriteText(Path, JsonSerializer.Serialize(this, Indented));

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
}
