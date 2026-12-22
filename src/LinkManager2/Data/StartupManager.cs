using System;
using Microsoft.Win32;

namespace LinkManager2.Data;

public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LinkManager";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is not null;
            }
            catch { return false; }
        }
    }

    /// <summary>Has Windows start the app in the tray, or no longer; a failure is the caller's to tell.</summary>
    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {Startup.TrayArg}");
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
