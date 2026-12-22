using System;
using System.Globalization;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2;

/// <summary>
/// The ways into an account. Its buttons stay enabled while one of them works, as disabling the one with the focus
/// would send it away, and do nothing until it is done.
/// </summary>
public sealed partial class LoginPage : Page
{
    private const string WebSignUpUrl = "https://lm.aelbak.dev/login?signup=1";
    private const int MinPasswordLength = 6;

    private bool _busy;
    private CancellationTokenSource? _webSignIn;

    public LoginPage()
    {
        InitializeComponent();
        EmailBox.OnEnter(async () => await SubmitAsync());
        PasswordBox.OnEnter(async () => await SubmitAsync());
        Loaded += OnLoaded;
    }

    private bool SigningUp => ReferenceEquals(ModeRadios.SelectedItem, SignUpMode);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        EmailBox.Focus(FocusState.Programmatic);
        if (!EnsureReady())
            return;
        await AppState.WaitReadyAsync();
        if (App.State.Auth.IsAuthenticated)
            GoToMain();
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs e) =>
        SubmitButton.Content = Strings.Get(SigningUp ? "Login_SubmitSignUp" : "Login_SubmitSignIn");

    private async void OnSubmit(object sender, RoutedEventArgs e) => await SubmitAsync();

    private async Task SubmitAsync()
    {
        if (TellIfBusy())
            return;
        var email = EmailBox.Text.Trim();
        var password = PasswordBox.Password;
        if (!MailAddress.TryCreate(email, out _))
        {
            Ask(EmailBox, "Login_InvalidEmail");
            return;
        }
        if (password.Length < MinPasswordLength)
        {
            Ask(PasswordBox, "Login_PasswordTooShort");
            return;
        }
        await RunAsync(
            Strings.Get("Login_Working"),
            async () =>
            {
                if (SigningUp)
                    await SignUpAsync(email, password);
                else
                    await App.State.Auth.SignInWithEmailAsync(email, password);
            }
        );
    }

    private async Task SignUpAsync(string email, string password)
    {
        var leaks = await LeakedPasswords.TimesLeakedAsync(password, SupabaseClientHolder.SupabaseUrl);
        if (leaks > 0)
        {
            PasswordBox.Focus(FocusState.Programmatic);
            StatusBar.Tell(InfoBarSeverity.Warning, LeakedPasswordMessage(leaks));
            return;
        }
        await App.State.Auth.SignUpWithEmailAsync(email, password);
        if (App.State.Auth.IsAuthenticated)
            return;
        StatusBar.Tell(InfoBarSeverity.Success, Strings.Get("Login_AccountCreated"));
        ModeRadios.SelectedIndex = 0;
    }

    /// <summary>The refusal of a password seen that many times in known leaks, with the count as the language of the
    /// app writes it.</summary>
    private static string LeakedPasswordMessage(long times) =>
        times == 1
            ? Strings.Get("Login_PasswordLeaked_One")
            : Strings.Format(
                "Login_PasswordLeaked_Many",
                times.ToString("N0", new CultureInfo(Strings.Get("App_LanguageTag")))
            );

    private async void OnForgotPassword(object sender, RoutedEventArgs e)
    {
        var email = EmailBox.Text.Trim();
        if (!MailAddress.TryCreate(email, out _))
        {
            Ask(EmailBox, "Login_EmailRequiredForReset");
            return;
        }
        await RunAsync(
            Strings.Get("Login_Working"),
            async () =>
            {
                await App.State.Auth.SendPasswordResetEmailAsync(email);
                StatusBar.Tell(InfoBarSeverity.Success, Strings.Format("Login_ResetEmailSent", email));
            }
        );
    }

    private async void OnGitHubSignIn(object sender, RoutedEventArgs e) => await SignInOnWebAsync("github", "GitHub");

    private async void OnDiscordSignIn(object sender, RoutedEventArgs e) =>
        await SignInOnWebAsync("discord", "Discord");

    /// <summary>Signs in with another service in the browser, until it comes back or the user gives up here.</summary>
    private async Task SignInOnWebAsync(string provider, string name)
    {
        if (TellIfBusy())
            return;
        using var cancel = _webSignIn = new CancellationTokenSource();
        CancelButton.Visibility = Visibility.Visible;
        await RunAsync(
            Strings.Format("Login_OpeningProvider", name),
            async () =>
            {
                if (await OAuthListener.RunWebAssistedAsync(App.State.Auth, provider, cancel.Token))
                    return;
                StatusBar.Tell(
                    InfoBarSeverity.Warning,
                    cancel.IsCancellationRequested
                        ? Strings.Get("Auth_Cancelled")
                        : Strings.Format("Login_OAuthIncomplete", name)
                );
            }
        );
        _webSignIn = null;
        if (CancelButton.HasFocus())
            EmailBox.Focus(FocusState.Programmatic);
        CancelButton.Visibility = Visibility.Collapsed;
    }

    private void OnCancelWebSignIn(object sender, RoutedEventArgs e)
    {
        EmailBox.Focus(FocusState.Programmatic);
        _webSignIn?.Cancel();
    }

    private void OnSignUpWeb(object sender, RoutedEventArgs e)
    {
        try
        {
            ItemActions.OpenPage(WebSignUpUrl);
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("Login_WebSignUpOpened"));
        }
        catch (Exception ex)
        {
            Diagnostics.Log("open sign-up page", ex);
            StatusBar.Tell(InfoBarSeverity.Error, Strings.Get("Error_Browser"));
        }
    }

    /// <summary>Runs one way in, unless another is under way, saying <paramref name="working"/> meanwhile, and goes to the list if it leaves someone signed in.</summary>
    private async Task RunAsync(string working, Func<Task> wayIn)
    {
        if (TellIfBusy() || !EnsureReady())
            return;
        _busy = true;
        StatusBar.Tell(InfoBarSeverity.Informational, working);
        try
        {
            await wayIn();
            if (App.State.Auth.IsAuthenticated)
                GoToMain();
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, SignInFailure.Describe(ex));
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Says what is under way, if anything is, and that waiting for the browser can be left.</summary>
    private bool TellIfBusy()
    {
        if (_busy)
            StatusBar.Tell(
                InfoBarSeverity.Informational,
                Strings.Get(_webSignIn is null ? "Login_Working" : "Login_WaitingForBrowser")
            );
        return _busy;
    }

    private static void GoToMain()
    {
        App.MainWindow.InstallSystemHooks();
        App.MainWindow.NavigateTo(typeof(MainPage));
    }

    private bool EnsureReady()
    {
        if (App.SupabaseReady)
            return true;
        StatusBar.Tell(InfoBarSeverity.Error, App.BootstrapError ?? Strings.Get("Error_Unexpected"));
        return false;
    }

    private void Ask(Control box, string key)
    {
        box.Focus(FocusState.Programmatic);
        StatusBar.Tell(InfoBarSeverity.Warning, Strings.Get(key));
    }
}
