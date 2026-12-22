using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;

namespace LinkManager2;

/// <summary>The pages of the window and the shortcuts that work on all of them.</summary>
public sealed partial class MainWindow : Window
{
    /// <summary>Goes to a page there is no way back from, as the sign-in or the list of an account.</summary>
    public void NavigateTo(Type page)
    {
        HideWindowStatus();
        RootFrameControl.Navigate(page, null, new EntranceNavigationTransitionInfo());
        RootFrameControl.BackStack.Clear();
    }

    /// <summary>Opens a page over the one on screen, which comes back as it was.</summary>
    public void Open(Type page)
    {
        HideWindowStatus();
        RootFrameControl.Navigate(
            page,
            null,
            new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight }
        );
    }

    public void GoBack()
    {
        if (!RootFrameControl.CanGoBack)
            return;
        HideWindowStatus();
        RootFrameControl.GoBack();
    }

    /// <summary>Goes back to the list from any page over it, at once; null while no one has signed in.</summary>
    public MainPage? ShowMainPage()
    {
        var stack = RootFrameControl.BackStack;
        while (stack.Count > 1)
            stack.RemoveAt(stack.Count - 1);
        if (RootFrameControl.Content is not MainPage)
            GoBack();
        return RootFrameControl.Content as MainPage;
    }

    private void OnListShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (DialogHelper.IsOpen || ShowMainPage() is not { } page)
            return;
        args.Handled = true;
        page.FocusList();
    }

    private void OnBackShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (DialogHelper.IsOpen || !RootFrameControl.CanGoBack)
            return;
        args.Handled = true;
        GoBack();
    }

    private async void OnShortcutsShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowShortcutsAsync();
    }

    public async Task ShowShortcutsAsync() =>
        await new ShortcutsDialog { XamlRoot = await ContentReadyAsync() }.ShowGuardedAsync();

    /// <summary>What dialogs open on, once the window has its content, which it does not yet when the app has just been opened for one of them.</summary>
    public async Task<XamlRoot> ContentReadyAsync()
    {
        if (!RootFrameControl.IsLoaded)
        {
            var loaded = new TaskCompletionSource();
            RootFrameControl.Loaded += (_, _) => loaded.TrySetResult();
            await loaded.Task;
        }
        return RootFrameControl.XamlRoot;
    }
}
