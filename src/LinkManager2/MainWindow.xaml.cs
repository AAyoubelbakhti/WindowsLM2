using System;
using System.Runtime.InteropServices;
using System.Text;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using WinRT.Interop;

namespace LinkManager2;

/// <summary>The window: its place on screen, its look, the tray icon, the global shortcut and the way out of the app.</summary>
public sealed partial class MainWindow : Window
{
    public Frame RootFrame => RootFrameControl;


    public RelayCommand ShowFromTrayCommand { get; }
    public RelayCommand ExitCommand { get; }
    public RelayCommand AddLinkCommand { get; }
    public RelayCommand SaveClipboardCommand { get; }
    public RelayCommand SearchCommand { get; }

    private const double MinWidth = 520;
    private const double MinHeight = 400;
    private const double DefaultDpi = 96;

    public string? HotkeyWarning { get; private set; }

    private readonly CommandLayerController _commandLayer;
    private GlobalHotkey? _hotkey;
    private bool _exitRequested;
    private bool _restartRequested;
    private bool _tornDown;
    private bool _hooksInstalled;
    private bool _startupNoticesTold;
    private LocalPreferences _prefs;
    private Windows.Graphics.RectInt32? _lastNormalBounds;

    public MainWindow()
    {
        ShowFromTrayCommand = new RelayCommand(ShowFromTray);
        ExitCommand = new RelayCommand(() =>
        {
            _exitRequested = true;
            TearDownAndExit();
        });
        _commandLayer = new CommandLayerController(this);
        AddLinkCommand = new RelayCommand(() => _commandLayer.AddLink());
        SaveClipboardCommand = new RelayCommand(() => _commandLayer.SaveClipboard());
        SearchCommand = new RelayCommand(() => _commandLayer.Search());
        InitializeComponent();
        RootGrid.FlowDirection = AppLanguage.Direction;
        Title = Strings.Get("Window_Title");
        _prefs = LocalPreferences.Load();
        UpdateTrayToolTip();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");
        ApplyBackdrop();
        ApplyTheme();
        KeepUsableSize();
        RestoreWindowBounds();

        Activated += OnActivated;
        RootFrameControl.Navigated += OnNavigated;
        Closed += OnClosed;
        AppWindow.Closing += OnAppWindowClosing;
        AppWindow.Changed += OnAppWindowChanged;
    }

    private double _minimumScale;

    /// <summary>Keeps the window from getting smaller than its dialogs, whatever the scale of the display it is on.</summary>
    private void KeepUsableSize()
    {
        if (AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter presenter)
            return;
        var scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / DefaultDpi;
        if (scale == _minimumScale)
            return;
        _minimumScale = scale;
        presenter.PreferredMinimumWidth = (int)(MinWidth * scale);
        presenter.PreferredMinimumHeight = (int)(MinHeight * scale);
    }

    /// <summary>
    /// Applies the persisted window size and position. If the saved position no longer
    /// falls on a visible display (monitor unplugged, resolution change) the window is
    /// centered on the nearest display keeping the saved size.
    /// </summary>
    private void RestoreWindowBounds()
    {
        if (_prefs.WindowWidth is not int w || _prefs.WindowHeight is not int h)
            return;

        if (_prefs.WindowX is int x && _prefs.WindowY is int y)
        {
            var rect = new Windows.Graphics.RectInt32(x, y, w, h);
            try
            {
                var area = Microsoft.UI.Windowing.DisplayArea.GetFromRect(
                    rect,
                    Microsoft.UI.Windowing.DisplayAreaFallback.None
                );
                if (area is not null)
                {
                    AppWindow.MoveAndResize(rect);
                    return;
                }
            }
            catch (Exception ex)
            {
                Diagnostics.Log("restore window bounds", ex);
            }
        }
        CenterWithSize(w, h);
    }

    private void CenterWithSize(int w, int h)
    {
        try
        {
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                AppWindow.Id,
                Microsoft.UI.Windowing.DisplayAreaFallback.Nearest
            );
            var wa = area.WorkArea;
            w = Math.Min(w, wa.Width);
            h = Math.Min(h, wa.Height);
            AppWindow.MoveAndResize(
                new Windows.Graphics.RectInt32(
                    wa.X + (wa.Width - w) / 2,
                    wa.Y + (wa.Height - h) / 2,
                    w,
                    h
                )
            );
        }
        catch (Exception ex)
        {
            Diagnostics.Log("center window", ex);
        }
    }

    /// <summary>Tracks the last visible, non-minimized, non-maximized bounds for persistence.</summary>
    private void OnAppWindowChanged(
        Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowChangedEventArgs args
    )
    {
        if (!args.DidPositionChange && !args.DidSizeChange)
            return;
        KeepUsableSize();
        if (!sender.IsVisible)
            return;
        if (
            sender.Presenter
            is not Microsoft.UI.Windowing.OverlappedPresenter
            {
                State: Microsoft.UI.Windowing.OverlappedPresenterState.Restored
            }
        )
            return;
        _lastNormalBounds = new Windows.Graphics.RectInt32(
            sender.Position.X,
            sender.Position.Y,
            sender.Size.Width,
            sender.Size.Height
        );
    }

    /// <summary>Persists the tracked bounds reloading preferences from disk first, so newer settings saved elsewhere are not clobbered.</summary>
    private void SaveWindowBounds()
    {
        if (_lastNormalBounds is not { } b)
            return;
        try
        {
            var prefs = LocalPreferences.Load();
            prefs.WindowX = b.X;
            prefs.WindowY = b.Y;
            prefs.WindowWidth = b.Width;
            prefs.WindowHeight = b.Height;
            prefs.Save();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("save window bounds", ex);
        }
    }

    /// <summary>
    /// Chooses the first page from the local session so a returning user lands straight on
    /// MainPage (SQLite cache, network-tolerant) instead of waiting on LoginPage. With a
    /// persisted session the system hooks are installed here too, since MainPage bypasses
    /// the LoginPage path that normally installs them.
    /// </summary>
    public void PrepareStartup(bool hasLocalSession)
    {
        if (hasLocalSession)
        {
            InstallSystemHooks();
            RootFrameControl.Navigate(
                typeof(MainPage),
                null,
                new SuppressNavigationTransitionInfo()
            );
        }
        else
        {
            RootFrameControl.Navigate(
                typeof(LoginPage),
                null,
                new SuppressNavigationTransitionInfo()
            );
        }
    }

    /// <summary>Creates the window without activating it and hides it into the tray for the --tray autostart path.</summary>
    public void StartHiddenInTray()
    {
        if (!_hooksInstalled)
            InstallSystemHooks();
        SetTrayVisible(true);
        AppWindow.Hide();
    }

    /// <summary>Routes a jump-list / tray startup verb onto the existing command-layer actions.</summary>
    public void RouteStartupAction(Data.StartupAction action)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            switch (action)
            {
                case Data.StartupAction.Add:
                    AddLinkCommand.Execute(null);
                    break;
                case Data.StartupAction.Search:
                    SearchCommand.Execute(null);
                    break;
                case Data.StartupAction.SaveClipboard:
                    SaveClipboardCommand.Execute(null);
                    break;
            }
        });
    }

    /// <summary>Puts the background of Windows behind the warm colors, or those alone.</summary>
    private void ApplyBackdrop()
    {
        SystemBackdrop = _prefs.MicaBackdrop ? new MicaBackdrop() : null;
        PlainBackground.Visibility = _prefs.MicaBackdrop ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Applies the saved theme preference to the root element. "system" clears the override so Windows decides.</summary>
    private void ApplyTheme() =>
        RootGrid.RequestedTheme = _prefs.Theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

    /// <summary>The tray tooltip names the configured global shortcut only while it is enabled.</summary>
    private void UpdateTrayToolTip() =>
        TrayIcon.ToolTipText = _prefs.GlobalHotkeyEnabled
            ? Strings.Format(
                "Tray_ToolTip",
                GlobalHotkey.Describe(_prefs.HotkeyModifiers, _prefs.HotkeyVirtualKey)
            )
            : Strings.Get("Window_Title");

    /// <summary>Changes a preference of this device, keeps it and applies it at once.</summary>
    public void ChangePreferences(Action<LocalPreferences> change)
    {
        var preferences = LocalPreferences.Load();
        change(preferences);
        preferences.Save();
        _prefs = preferences;
        UpdateTrayToolTip();
        ApplyBackdrop();
        ApplyTheme();
        if (!_hooksInstalled)
            return;
        SetTrayVisible(_prefs.MinimizeToTrayOnClose);
        UninstallHotkey();
        if (_prefs.GlobalHotkeyEnabled)
            InstallHotkey();
    }

    public void InstallSystemHooks()
    {
        _hooksInstalled = true;
        if (_prefs.MinimizeToTrayOnClose)
            SetTrayVisible(true);
        if (_prefs.GlobalHotkeyEnabled)
            InstallHotkey();
    }

    public void UninstallSystemHooks()
    {
        _hooksInstalled = false;
        SetTrayVisible(false);
        UninstallHotkey();
    }

    /// <summary>Whether the user is in the window, where the screen reader says what it tells.</summary>
    public bool IsActive { get; private set; }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        IsActive = args.WindowActivationState != WindowActivationState.Deactivated;
        TellStartupNotices();
        if (IsActive)
            (RootFrameControl.Content as MainPage)?.SyncIfStale();
    }

    private void OnNavigated(object sender, NavigationEventArgs args)
    {
        if (args.Content is MainPage page)
            page.Loaded += OnMainPageLoaded;
    }

    private void OnMainPageLoaded(object sender, RoutedEventArgs args)
    {
        ((MainPage)sender).Loaded -= OnMainPageLoaded;
        TellStartupNotices();
    }

    /// <summary>
    /// Once the main page is loaded and the window active, says what this start changed without being asked: that the
    /// data of this device were damaged, or that an update removed the loaded translation, which it forgets only then. It
    /// goes in the window's own status line, as the startup messages of the main page would overwrite it in theirs
    /// before it is heard.
    /// </summary>
    private void TellStartupNotices()
    {
        if (_startupNoticesTold || !IsActive || RootFrameControl.Content is not MainPage { IsLoaded: true })
            return;
        _startupNoticesTold = true;
        RootFrameControl.Navigated -= OnNavigated;
        var notices = new List<string>();
        if (App.State.LostCache)
            notices.Add(Strings.Get("Startup_CacheLost"));
        if (LoadedTranslation.TakeRemovedNotice())
            notices.Add(Strings.Get("Main_TranslationRemovedOnUpdate"));
        if (notices.Count > 0)
            ShowWindowStatus(string.Join(' ', notices));
    }

    public void SetStatus(string text)
    {
        if (RootFrameControl.Content is MainPage { IsLoaded: true } mp)
        {
            mp.SetStatus(text);
            return;
        }
        ShowWindowStatus(text);
    }

    /// <summary>Shows <paramref name="text"/> in the line under any page and has the screen reader say it.</summary>
    private void ShowWindowStatus(string text)
    {
        WindowStatusText.Visibility = Visibility.Visible;
        WindowStatusText.Tell(text);
    }

    /// <summary>Takes the line away with the page it was about.</summary>
    private void HideWindowStatus() => WindowStatusText.Visibility = Visibility.Collapsed;

    public void ShowFromTray()
    {
        if (
            AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
            {
                State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized
            } p
        )
        {
            p.Restore();
        }
        AppWindow.Show();
        Activate();
        SetForegroundWindow(WindowNative.GetWindowHandle(this));
    }

    /// <summary>Best-effort tray visibility toggle; the tray helper occasionally races teardown, so a
    /// failure here is swallowed rather than surfaced to the user.</summary>
    private void SetTrayVisible(bool visible)
    {
        try
        {
            TrayIcon.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
            {
                RenameTrayHelperWindow();
                DispatcherQueue.TryEnqueue(RenameTrayHelperWindow);
            }
        }
        catch { }
    }

    private void RenameTrayHelperWindow()
    {
        EnumThreadWindows(
            GetCurrentThreadId(),
            (hWnd, _) =>
            {
                var sb = new StringBuilder(64);
                if (
                    GetWindowText(hWnd, sb, sb.Capacity) > 0
                    && sb.ToString().StartsWith("H.NotifyIcon", StringComparison.Ordinal)
                )
                {
                    SetWindowText(hWnd, Strings.Get("Window_Title"));
                }
                return true;
            },
            IntPtr.Zero
        );
    }

    private void InstallHotkey()
    {
        if (_hotkey is not null)
            return;
        _hotkey = new GlobalHotkey(this, _prefs.HotkeyModifiers, _prefs.HotkeyVirtualKey);
        _hotkey.Pressed += (_, _) => _commandLayer.Show();
        var combo = GlobalHotkey.Describe(_prefs.HotkeyModifiers, _prefs.HotkeyVirtualKey);
        HotkeyWarning = _hotkey.IsRegistered
            ? null
            : Strings.Format("Hotkey_RegisterWarning", combo);
    }

    private void UninstallHotkey()
    {
        _hotkey?.Dispose();
        _hotkey = null;
        HotkeyWarning = null;
    }

    /// <summary>Best-effort teardown on exit: every dispose is independently guarded so one failing
    /// resource can't leave the others leaked or block process exit.</summary>
    private void TearDownAndExit()
    {
        if (_tornDown)
            return;
        _tornDown = true;
        SaveWindowBounds();
        try
        {
            App.State?.Close();
        }
        catch { }
        try
        {
            UninstallHotkey();
        }
        catch { }
        try
        {
            TrayIcon.Dispose();
        }
        catch { }
        try
        {
            SupabaseClientHolder.Shutdown();
        }
        catch { }
        if (_restartRequested)
            AppLanguage.ReleaseInstanceKey();
        Environment.Exit(0);
    }

    /// <summary>Opens the app again and closes this instance, so a new UI language takes effect. False, and
    /// nothing closes, when the new instance could not start.</summary>
    public bool Restart()
    {
        if (!AppLanguage.StartAfterThisOne())
            return false;
        _restartRequested = true;
        _exitRequested = true;
        TearDownAndExit();
        return true;
    }

    private void OnAppWindowClosing(
        Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowClosingEventArgs args
    )
    {
        SaveWindowBounds();
        if (_exitRequested || !_hooksInstalled || !_prefs.MinimizeToTrayOnClose)
            return;
        args.Cancel = true;
        AppWindow.Hide();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        TearDownAndExit();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private delegate bool EnumThreadDelegate(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(
        uint dwThreadId,
        EnumThreadDelegate lpfn,
        IntPtr lParam
    );

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowText(IntPtr hWnd, string lpString);
}
