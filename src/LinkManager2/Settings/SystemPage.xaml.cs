using LinkManager2.Data;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace LinkManager2.Settings;

/// <summary>How the app behaves on this device: the tray, the start with Windows, the notifications and the shortcut that calls it from anywhere.</summary>
public sealed partial class SystemPage : SubPage
{
    private bool _showing;

    public SystemPage()
    {
        InitializeComponent();
        Show();
        Loaded += (_, _) => TellHotkeyWarning();
    }

    private void Show()
    {
        _showing = true;
        var preferences = LocalPreferences.Load();
        TrayToggle.IsOn = preferences.MinimizeToTrayOnClose;
        StartupToggle.IsOn = StartupManager.IsEnabled;
        NotificationsToggle.IsOn = preferences.NotificationsEnabled;
        HotkeyToggle.IsOn = preferences.GlobalHotkeyEnabled;
        HotkeyButton.IsEnabled = preferences.GlobalHotkeyEnabled;
        ShowHotkey(preferences);
        _showing = false;
    }

    private void ShowHotkey(LocalPreferences preferences) =>
        HotkeyButton.Content =
            HotkeyButton.IsChecked == true
                ? Strings.Get("Settings_HotkeyCapturing")
                : Strings.Format(
                    "Settings_HotkeyChange",
                    GlobalHotkey.Describe(preferences.HotkeyModifiers, preferences.HotkeyVirtualKey)
                );

    private void OnTrayToggled(object sender, RoutedEventArgs e) =>
        Change(p => p.MinimizeToTrayOnClose = TrayToggle.IsOn);

    private void OnNotificationsToggled(object sender, RoutedEventArgs e) =>
        Change(p => p.NotificationsEnabled = NotificationsToggle.IsOn);

    private void OnHotkeyToggled(object sender, RoutedEventArgs e)
    {
        if (!Change(p => p.GlobalHotkeyEnabled = HotkeyToggle.IsOn))
            return;
        HotkeyButton.IsEnabled = HotkeyToggle.IsOn;
        TellHotkeyWarning();
    }

    private void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (!_showing)
            Try(() => StartupManager.SetEnabled(StartupToggle.IsOn));
    }

    private bool Change(Action<LocalPreferences> change) =>
        !_showing && Try(() => App.MainWindow.ChangePreferences(change));

    /// <summary>Makes a change, or says it could not be made and shows the settings as they are.</summary>
    private bool Try(Action change)
    {
        try
        {
            change();
            StatusBar.Clear();
            return true;
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Strings.Format("Settings_NotSaved", Failure.DescribeLocal(ex)));
            Show();
            return false;
        }
    }

    /// <summary>Says that another app has the shortcut, if it could not be taken.</summary>
    private bool TellHotkeyWarning()
    {
        if (App.MainWindow.HotkeyWarning is not { } warning)
            return false;
        StatusBar.Tell(InfoBarSeverity.Warning, warning);
        return true;
    }

    private void OnHotkeyClick(object sender, RoutedEventArgs e)
    {
        ShowHotkey(LocalPreferences.Load());
        if (HotkeyButton.IsChecked == true)
            HotkeyButton.Say(Strings.Get("Settings_HotkeyCapturing"));
    }

    private void OnHotkeyLostFocus(object sender, RoutedEventArgs e) => StopCapture();

    private void StopCapture()
    {
        HotkeyButton.IsChecked = false;
        ShowHotkey(LocalPreferences.Load());
    }

    protected override bool TakesEscape()
    {
        if (HotkeyButton.IsChecked != true)
            return false;
        StopCapture();
        HotkeyButton.Say(Strings.Get("Settings_HotkeyCancelled"));
        return true;
    }

    /// <summary>
    /// Takes the first letter or digit pressed with Shift and with Ctrl or Alt as the new shortcut. Any other would take
    /// from every app what they use it for: Ctrl+C, the capitals or, as AltGr is Ctrl and Alt, the @ of many keyboards.
    /// </summary>
    private void OnHotkeyKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (HotkeyButton.IsChecked != true || e.Key is not (>= VirtualKey.Number0 and <= VirtualKey.Z))
            return;
        e.Handled = true;
        var modifiers =
            (IsDown(VirtualKey.Control) ? GlobalHotkey.Control : 0)
            | (IsDown(VirtualKey.Shift) ? GlobalHotkey.Shift : 0)
            | (IsDown(VirtualKey.Menu) ? GlobalHotkey.Alt : 0);
        if ((modifiers & GlobalHotkey.Shift) == 0 || modifiers == GlobalHotkey.Shift)
        {
            StatusBar.Tell(InfoBarSeverity.Warning, Strings.Get("Settings_HotkeyNeedsModifier"));
            return;
        }
        var saved = Try(
            () =>
                App.MainWindow.ChangePreferences(p =>
                {
                    p.HotkeyModifiers = modifiers;
                    p.HotkeyVirtualKey = (uint)e.Key;
                })
        );
        StopCapture();
        if (saved && !TellHotkeyWarning())
            StatusBar.Tell(
                InfoBarSeverity.Success,
                Strings.Format("Settings_HotkeySet", GlobalHotkey.Describe(modifiers, (uint)e.Key))
            );
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
