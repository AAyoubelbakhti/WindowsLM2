using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace LinkManager2;

/// <summary>A shortcut Windows gives the app from anywhere, while this lives.</summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    public const uint Control = 0x0002;
    public const uint Shift = 0x0004;
    public const uint Alt = 0x0001;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int HotkeyId = 0x4C4D;

    public event EventHandler? Pressed;

    public bool IsRegistered { get; private set; }

    private readonly IntPtr _hwnd;
    private readonly Window _window;
    private readonly SUBCLASSPROC _subclass;

    public GlobalHotkey(Window window, uint modifiers, uint virtualKey)
    {
        _window = window;
        _hwnd = WindowNative.GetWindowHandle(window);
        _subclass = SubclassProc;
        SetWindowSubclass(_hwnd, _subclass, HotkeyId, IntPtr.Zero);
        IsRegistered = RegisterHotKey(_hwnd, HotkeyId, modifiers | MOD_NOREPEAT, virtualKey);
    }

    public static string Describe(uint modifiers, uint virtualKey)
    {
        var parts = new System.Collections.Generic.List<string>();
        if ((modifiers & Control) != 0)
            parts.Add(Strings.Get("Hotkey_Ctrl"));
        if ((modifiers & Shift) != 0)
            parts.Add(Strings.Get("Hotkey_Shift"));
        if ((modifiers & Alt) != 0)
            parts.Add(Strings.Get("Hotkey_Alt"));
        if ((modifiers & MOD_WIN) != 0)
            parts.Add(Strings.Get("Hotkey_Win"));
        parts.Add(((char)virtualKey).ToString());
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        if (IsRegistered)
            UnregisterHotKey(_hwnd, HotkeyId);
        RemoveWindowSubclass(_hwnd, _subclass, HotkeyId);
        IsRegistered = false;
    }

    private IntPtr SubclassProc(
        IntPtr hWnd,
        uint uMsg,
        IntPtr wParam,
        IntPtr lParam,
        IntPtr uIdSubclass,
        IntPtr dwRefData
    )
    {
        if (uMsg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            _window.DispatcherQueue.TryEnqueue(() => Pressed?.Invoke(this, EventArgs.Empty));
        }
        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private delegate IntPtr SUBCLASSPROC(
        IntPtr hWnd,
        uint uMsg,
        IntPtr wParam,
        IntPtr lParam,
        IntPtr uIdSubclass,
        IntPtr dwRefData
    );

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("comctl32.dll", CharSet = CharSet.Auto)]
    private static extern bool SetWindowSubclass(
        IntPtr hWnd,
        SUBCLASSPROC pfnSubclass,
        IntPtr uIdSubclass,
        IntPtr dwRefData
    );

    [DllImport("comctl32.dll", CharSet = CharSet.Auto)]
    private static extern bool RemoveWindowSubclass(
        IntPtr hWnd,
        SUBCLASSPROC pfnSubclass,
        IntPtr uIdSubclass
    );

    [DllImport("comctl32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr DefSubclassProc(
        IntPtr hWnd,
        uint uMsg,
        IntPtr wParam,
        IntPtr lParam
    );
}
