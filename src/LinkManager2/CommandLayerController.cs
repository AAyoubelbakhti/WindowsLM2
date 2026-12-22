using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2;

/// <summary>What the global shortcut, the tray and the jump list do, from anywhere in Windows: open the window, search, and save or open what is in the clipboard, the browser or Explorer.</summary>
internal sealed class CommandLayerController
{
    private readonly MainWindow _window;

    public CommandLayerController(MainWindow window) => _window = window;

    public async void Show()
    {
        var foreground = GetForegroundWindow();
        _window.ShowFromTray();
        if (!IsFree())
            return;
        var dlg = new CommandLayerDialog { XamlRoot = await _window.ContentReadyAsync() };
        await dlg.ShowGuardedAsync();
        RecoverFocus();
        Dispatch(dlg.Chosen, foreground);
    }

    public async void AddLink()
    {
        _window.ShowFromTray();
        if (IsFree())
            await QuickAddAsync(string.Empty, string.Empty);
    }

    /// <summary>Whether something can be opened, which it cannot over the dialog that is open: it says so.</summary>
    private bool IsFree()
    {
        if (DialogHelper.IsOpen)
            _window.SetStatus(Strings.Get("Layer_CloseDialogFirst"));
        return !DialogHelper.IsOpen;
    }

    public async void SaveClipboard() => await SaveClipboardTargetAsync();

    public void Search()
    {
        _window.ShowFromTray();
        if (IsFree())
            _window.ShowMainPage()?.FocusSearch();
    }

    private async void Dispatch(char key, IntPtr savedForeground)
    {
        switch (key)
        {
            case 'g':
                _window.ShowFromTray();
                break;
            case 'f':
                Search();
                break;
            case 'a':
                await OpenClipboardTargetAsync();
                break;
            case 'p':
                await SaveClipboardTargetAsync();
                break;
            case 'h':
                _window.ShowFromTray();
                await _window.ShowShortcutsAsync();
                break;
            case 'l':
                var cap = await CaptureBrowserUrlAsync(savedForeground);
                _window.ShowFromTray();
                if (cap is not null)
                    await QuickAddAsync(cap.Title ?? string.Empty, cap.Url);
                else
                    _window.SetStatus(Strings.Get("Layer_BrowserUrlUnreadable"));
                break;
            case 'r':
                var path = ExplorerPathReader.GetSelectedPath(savedForeground);
                _window.ShowFromTray();
                if (!string.IsNullOrEmpty(path))
                {
                    var title = System.IO.Path.GetFileName(path);
                    await QuickAddAsync(string.IsNullOrEmpty(title) ? path : title, path);
                }
                else
                    _window.SetStatus(Strings.Get("Layer_NoExplorerWindow"));
                break;
        }
    }

    /// <summary>Adds a link from outside the list, which then shows it, and tells it in a notification too, as the window may go back behind the others.</summary>
    private async Task QuickAddAsync(string title, string value)
    {
        if (!await IsReadyToSaveAsync())
            return;
        var added = await LinkEditor.AddAsync(await _window.ContentReadyAsync(), title, value);
        if (added is not { } saved)
        {
            RecoverFocus();
            return;
        }
        if (_window.RootFrame.Content is MainPage page)
            page.ShowAdded(saved);
        else
            _window.SetStatus(saved.Message);
        Notifications.Show(
            Strings.Get(
                saved.Outcome == WriteOutcome.Queued ? "Layer_NotificationQueued" : "Layer_NotificationSaved"
            ),
            saved.Message
        );
        if (await LinkEditor.CompleteAsync(saved))
            (_window.RootFrame.Content as MainPage)?.ShowChanges();
    }

    /// <summary>Whether there is an account to save in, which it asks for if not. It waits for the window, the session and the lists, still being read when the app has just been opened for this.</summary>
    private async Task<bool> IsReadyToSaveAsync()
    {
        await _window.ContentReadyAsync();
        if (App.SupabaseReady)
        {
            await AppState.WaitReadyAsync();
            App.State.LoadCached();
            if (App.State.Auth.IsAuthenticated)
                return true;
        }
        _window.SetStatus(Strings.Get("Layer_SignInFirst"));
        return false;
    }

    /// <summary>Gives the focus to the list when it had none before the dialog, as when the app was opened for it.</summary>
    private void RecoverFocus() => (_window.RootFrame.Content as MainPage)?.RecoverFocus();

    private async Task OpenClipboardTargetAsync()
    {
        if (await ReadClipboardAsync() is not { } target)
            return;
        try
        {
            ItemActions.OpenPage(target.Value);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("open clipboard", ex);
            _window.SetStatus(Strings.Get("Layer_ClipboardOpenError"));
        }
    }

    private async Task SaveClipboardTargetAsync()
    {
        _window.ShowFromTray();
        if (IsFree() && await IsReadyToSaveAsync() && await ReadClipboardAsync() is { } target)
            await QuickAddAsync(
                target.Type == ItemTypes.Path ? System.IO.Path.GetFileName(target.Value) : string.Empty,
                target.Value
            );
    }

    /// <summary>The link or path in the clipboard, or null, having said why there is none.</summary>
    private async Task<LinkTarget?> ReadClipboardAsync()
    {
        try
        {
            var content = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (!content.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
            {
                _window.SetStatus(Strings.Get("Layer_ClipboardNoText"));
                return null;
            }
            var text = await content.GetTextAsync();
            var target = Validation.Parse(text);
            if (target is null)
                _window.SetStatus(
                    Strings.Get(
                        string.IsNullOrWhiteSpace(text) ? "Layer_ClipboardEmpty" : "Layer_ClipboardNotTarget"
                    )
                );
            return target;
        }
        catch (Exception ex)
        {
            Diagnostics.Log("read clipboard", ex);
            _window.SetStatus(Strings.Get("Layer_ClipboardReadError"));
            return null;
        }
    }

    /// <summary>
    /// Reads the browser URL off the UI thread (the UIA tree walk can take seconds) and
    /// refuses windows of this process to avoid an in-proc UIA self-interrogation deadlock.
    /// </summary>
    private static async Task<BrowserUrlReader.Capture?> CaptureBrowserUrlAsync(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || IsOwnWindow(hwnd))
            return null;
        return await Task.Run(() => BrowserUrlReader.TryCapture(hwnd));
    }

    private static bool IsOwnWindow(IntPtr hwnd)
    {
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
