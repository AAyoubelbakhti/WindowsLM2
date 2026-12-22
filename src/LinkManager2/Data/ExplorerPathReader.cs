using System.Runtime.InteropServices;

namespace LinkManager2.Data;

/// <summary>Reads which file or folder is selected in an Explorer window or on the desktop.</summary>
public static class ExplorerPathReader
{
    private const int DesktopFolder = 0;
    private const int DesktopWindow = 8;
    private const int WithDispatch = 1;
    private const string VirtualPrefix = "::";
    private const string TabClass = "ShellTabWindowClass";
    private const string DesktopClass = "WorkerW";

    private static readonly Guid TopLevelBrowser = new("4c96be40-915c-11cf-99d3-00aa004ae837");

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
                if ((IntPtr)(long)window.HWND == activeHwnd && IsActiveTab(window, activeHwnd))
                    return PathIn(window.Document);
            }

            if (IsDesktop(activeHwnd))
            {
                var handle = 0;
                var desktop = shell.Windows().FindWindowSW(DesktopFolder, null, DesktopWindow, ref handle, WithDispatch);
                return PathIn(desktop.Document);
            }
        }
        catch (Exception ex) { Diagnostics.Log("explorer path capture", ex); }
        return null;
    }

    /// <summary>What is selected in the view, or else its folder; null in one that is no folder of the disk, as Home or This PC.</summary>
    private static string? PathIn(dynamic view)
    {
        var selection = view.SelectedItems();
        string path = selection.Count > 0 ? selection.Item(0).Path : view.Folder.Self.Path;
        return path.StartsWith(VirtualPrefix, StringComparison.Ordinal) ? null : path;
    }

    /// <summary>Whether the view is that of the tab in sight: every tab of a window gives the handle of the window. One that cannot tell is taken for it.</summary>
    private static bool IsActiveTab(object view, IntPtr hwnd)
    {
        var active = FindWindowEx(hwnd, IntPtr.Zero, TabClass, null);
        if (active == IntPtr.Zero)
            return true;
        try
        {
            ((IServiceProvider)view).QueryService(TopLevelBrowser, typeof(IShellBrowser).GUID, out var browser);
            ((IShellBrowser)browser).GetWindow(out var own);
            return own == active;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("explorer tab", ex);
            return true;
        }
    }

    /// <summary>Whether it is the desktop, which has another window in front after Windows shows it.</summary>
    private static bool IsDesktop(IntPtr hwnd)
    {
        if (hwnd == GetShellWindow())
            return true;
        var name = new char[DesktopClass.Length + 2];
        var length = GetClassName(hwnd, name, name.Length);
        return new string(name, 0, length) == DesktopClass;
    }

    [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        void QueryService(in Guid service, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object found);
    }

    [ComImport, Guid("000214e2-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow(out IntPtr hwnd);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, [Out] char[] name, int length);
}
