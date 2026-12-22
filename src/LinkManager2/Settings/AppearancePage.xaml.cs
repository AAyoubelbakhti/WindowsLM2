using System.Globalization;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LinkManager2.Settings;

/// <summary>The theme, the background and the language of the app, with the translation loaded to try it. Each choice applies at once; the language, on the next start.</summary>
public sealed partial class AppearancePage : SubPage
{
    public AppearancePage()
    {
        InitializeComponent();
        foreach (var (tag, name) in AppLanguage.Offered)
            LanguageRadios.Items.Add(new RadioButton { Content = name, Tag = tag, Language = tag });
        ShowChoices();
        ShowTranslation();
        ShowRestartBar();
    }

    private static LocalPreferences Saved => LocalPreferences.Load();

    private static string SavedLanguage => AppLanguage.Normalize(Saved.Language);

    /// <summary>Shows the choices saved, which the options tell as if the user had made them: only one that is not the saved one is a change.</summary>
    private void ShowChoices()
    {
        Choose(ThemeRadios, Saved.Theme);
        Choose(LanguageRadios, SavedLanguage);
        MicaToggle.IsOn = Saved.MicaBackdrop;
    }

    /// <summary>Selects the option tagged <paramref name="tag"/>, or the first one, which follows Windows.</summary>
    private static void Choose(RadioButtons options, string tag) =>
        options.SelectedItem =
            options.Items.Cast<RadioButton>().FirstOrDefault(o => (string)o.Tag == tag) ?? options.Items[0];

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeRadios.SelectedItem is RadioButton { Tag: string theme } && theme != Saved.Theme)
            Change(p => p.Theme = theme);
    }

    private void OnMicaToggled(object sender, RoutedEventArgs e)
    {
        if (MicaToggle.IsOn != Saved.MicaBackdrop)
            Change(p => p.MicaBackdrop = MicaToggle.IsOn);
    }

    /// <summary>Keeps the chosen language. When the restart bar comes up with it, the screen reader says the bar's message after the choice, as the bar does not say itself.</summary>
    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageRadios.SelectedItem is not RadioButton { Tag: string language } || language == SavedLanguage)
            return;
        if (!Change(p => p.Language = language))
            return;
        if (ShowRestartBar() is { } restartHint)
            LanguageRadios.Say(restartHint);
        else if (LoadedTranslation.Current is not null)
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("Settings_LanguageUnderTranslation"));
    }

    /// <summary>Makes a change the user asked for, or says it could not be made and shows the choices as they are, once the options are done with the one just made, as they take no other until then. Returns whether it was made.</summary>
    private bool Change(Action<LocalPreferences> change)
    {
        try
        {
            App.MainWindow.ChangePreferences(change);
            StatusBar.Clear();
            return true;
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Strings.Format("Settings_NotSaved", Failure.DescribeLocal(ex)));
            DispatcherQueue.TryEnqueue(ShowChoices);
            return false;
        }
    }

    private void OnRestartForLanguage(object sender, RoutedEventArgs e)
    {
        if (!App.MainWindow.Restart())
            StatusBar.Tell(InfoBarSeverity.Error, Strings.Get("Settings_LanguageRestartFailed"));
    }

    /// <summary>Whether the loaded translation or, as it goes before the language, the saved language without one
    /// changed since this process started, which only a restart applies.</summary>
    private static bool RestartPending =>
        (
            LoadedTranslation.Current is null
            && AppLanguage.Normalize(LocalPreferences.Load().Language) != AppLanguage.AtStart
        )
        || !ReferenceEquals(LoadedTranslation.Current, AppLanguage.TranslationAtStart);

    /// <summary>Shows the restart bar while a restart is pending. It goes by its visibility, with IsOpen always set,
    /// because an InfoBar says itself each time IsOpen changes, which would be one more announcement beside the one of
    /// the change. Returns the bar's message when the bar has just come up, for the change to say it, else
    /// null.</summary>
    private string? ShowRestartBar()
    {
        var wasShown = LanguageRestartBar.Visibility == Visibility.Visible;
        var pending = RestartPending;
        LanguageRestartBar.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        return pending && !wasShown ? LanguageRestartBar.Message : null;
    }

    /// <summary>Says which translation is loaded, if any: its language, when and how many texts.</summary>
    private void ShowTranslation()
    {
        var translation = LoadedTranslation.Current;
        TranslationText.Visibility = RemoveTranslationButton.Visibility = translation is null
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (translation is not null)
            TranslationText.Text = Strings.Format(
                "Settings_TranslationInfo",
                LanguageName(translation.Language),
                translation.Loaded.LocalDateTime,
                translation.Texts.Count
            );
    }

    /// <summary>Loads a translation file from the portal and says how many of its texts the app took. Whatever goes
    /// wrong is said instead, as an exception out of this handler would close the app.</summary>
    private async void OnLoadTranslation(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await PickTranslationAsync() is not { } file)
                return;
            var (translation, discarded) = await ReadTranslationAsync(file);
            LoadedTranslation.Save(translation, App.Version);
            ShowTranslation();
            Announce(WithRestartHint(LoadedMessage(translation, discarded), ShowRestartBar()));
        }
        catch (TranslationFileException ex)
        {
            if (ex.InnerException is { } cause)
                Diagnostics.Log("read translation", cause);
            Announce(Strings.Get(ProblemKey(ex.Problem)));
        }
        catch (Exception ex)
        {
            Announce(Strings.Format("Common_Error", Failure.DescribeLocal(ex)));
        }
    }

    private static async Task<StorageFile?> PickTranslationAsync()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(
            picker,
            WindowNative.GetWindowHandle(App.MainWindow)
        );
        picker.FileTypeFilter.Add(".resw");
        picker.FileTypeFilter.Add(".xml");
        return await picker.PickSingleFileAsync();
    }

    /// <summary>Reads <paramref name="file"/> as a translation off the UI thread; a file that cannot be read at all
    /// counts as unreadable.</summary>
    /// <exception cref="TranslationFileException">The file is not a translation the app can take.</exception>
    private static async Task<(Translation Translation, int Discarded)> ReadTranslationAsync(
        StorageFile file
    )
    {
        try
        {
            await using var stream = await file.OpenStreamForReadAsync();
            return await Task.Run(() => TranslationFile.Read(stream, Strings.Base));
        }
        catch (Exception ex) when (ex is not TranslationFileException)
        {
            throw new TranslationFileException(TranslationProblem.Unreadable, ex);
        }
    }

    private static string LoadedMessage(Translation translation, int discarded) =>
        discarded == 0
            ? Strings.Format(
                "Settings_TranslationLoaded",
                LanguageName(translation.Language),
                translation.Texts.Count
            )
            : Strings.Format(
                "Settings_TranslationLoadedDiscarded",
                LanguageName(translation.Language),
                translation.Texts.Count,
                discarded
            );

    private static string ProblemKey(TranslationProblem problem) =>
        problem switch
        {
            TranslationProblem.TooLarge => "Settings_TranslationTooLarge",
            TranslationProblem.Unreadable => "Settings_TranslationUnreadable",
            TranslationProblem.NoUsableText => "Settings_TranslationNoUsableText",
            _ => "Settings_TranslationNotOurs",
        };

    /// <summary>Removes the loaded translation. Its button goes away, so the focus moves first to the message, which
    /// the screen reader says as the one announcement of the change.</summary>
    private void OnRemoveTranslation(object sender, RoutedEventArgs e)
    {
        try
        {
            LoadedTranslation.Remove();
        }
        catch (Exception ex)
        {
            Announce(Strings.Format("Common_Error", Failure.DescribeLocal(ex)));
            return;
        }
        StatusBar.Clear();
        Announce(
            WithRestartHint(Strings.Get("Settings_TranslationRemoved"), ShowRestartBar()),
            atFocus: true
        );
        ShowTranslation();
    }

    /// <summary>The name of a language in the UI language, as "ucraniano" in Spanish.</summary>
    private static string LanguageName(string language) =>
        CultureInfo.GetCultureInfo(language).DisplayName;

    /// <summary><paramref name="message"/> followed by the message of the restart bar when the change has just
    /// brought it up, so a single announcement tells both.</summary>
    private static string WithRestartHint(string message, string? restartHint) =>
        restartHint is null ? message : $"{message} {restartHint}";

    /// <summary>Shows <paramref name="text"/> under the translation buttons and has the screen reader say it once:
    /// by moving the focus there when <paramref name="atFocus"/>, for when the focused button goes away, else as a
    /// live region.</summary>
    private void Announce(string text, bool atFocus = false)
    {
        TranslationStatusText.Text = text;
        TranslationStatusText.Visibility = Visibility.Visible;
        if (atFocus)
            TranslationStatusText.Focus(FocusState.Programmatic);
        else
            TranslationStatusText.Tell(text);
    }
}
