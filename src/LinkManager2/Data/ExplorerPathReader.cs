using System.Runtime.InteropServices;

namespace LinkManager2.Data;

/// <summary>Reads which file or folder is selected in an Explorer window or on the desktop.</summary>
public static class ExplorerPathReader
{
    private const int DesktopFolder = 0;
    private const int DesktopWindow = 8;
    private const int WithDispatch = 1;

    public static string? GetSelectedPath(IntPtr hwnd = default)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return null;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null) return null;

            var activeHwnd = hwnd == IntPtr.Zero ? GetForegroundWindow() : hwnd;

            foreach (var window in shell.Windows())
            {
                if ((IntPtr)(long)window.HWND == activeHwnd)
                {
                    var selection = window.Document.SelectedItems();
                    if (selection.Count > 0) return selection.Item(0).Path;
                    return window.Document.Folder.Self.Path;
                }
            }

            if (activeHwnd == GetShellWindow())
            {
                var handle = 0;
                var desktop = shell.Windows().FindWindowSW(DesktopFolder, null, DesktopWindow, ref handle, WithDispatch);
                var selection = desktop.Document.SelectedItems();
                return selection.Count > 0 ? selection.Item(0).Path : desktop.Document.Folder.Self.Path;
            }
        }
        catch (Exception ex) { Diagnostics.Log("explorer path capture", ex); }
        return null;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
}
