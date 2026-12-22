using LinkManager2.Data;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>The keyboard shortcuts, one in each row, so a screen reader can go through them one by one.</summary>
public sealed partial class ShortcutsDialog : ContentDialog
{
    public ShortcutsDialog()
    {
        InitializeComponent();
        var preferences = LocalPreferences.Load();
        var shortcuts = Strings.Get("Shortcuts_Rows").Split('\n').ToList();
        if (preferences.GlobalHotkeyEnabled)
        {
            var hotkey = GlobalHotkey.Describe(preferences.HotkeyModifiers, preferences.HotkeyVirtualKey);
            shortcuts.AddRange(Strings.Format("Shortcuts_GlobalRows", hotkey).Split('\n'));
        }
        ShortcutsList.ItemsSource = shortcuts;
        Loaded += (_, _) => ShortcutsList.FocusRow(shortcuts[0]);
    }
}
