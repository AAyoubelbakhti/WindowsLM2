using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Settings;

/// <summary>What goes with the account about its links: the actions of their menu, their history and what is seen of them when shared. Each change is saved at once, and goes back if it cannot be.</summary>
public sealed partial class LinksPage : SubPage
{
    private const string VisibleActions = "actions_visible";

    private static readonly (string Action, string LabelKey)[] Actions =
    [
        ("copy", "Settings_ActionCopy"),
        ("share", "Settings_ActionShare"),
        ("email", "Settings_ActionEmail"),
        ("publink", "Settings_ActionPublink"),
        ("edit", "Settings_ActionEdit"),
        ("tags", "Settings_ActionTags"),
        ("history", "Settings_ActionHistory"),
        ("check", "Settings_ActionCheck"),
        ("archive", "Settings_ActionArchive"),
    ];

    private readonly SemaphoreSlim _asking = new(1, 1);
    private int _saves;
    private bool _showing;

    public LinksPage()
    {
        InitializeComponent();
        foreach (var (action, labelKey) in Actions)
        {
            var box = new CheckBox { Content = Strings.Get(labelKey), Tag = action };
            box.Click += OnActionClick;
            ActionsPanel.Children.Add(box);
        }
        Show(App.State.Settings);
        Loaded += async (_, _) => await ReadAsync();
    }

    private IEnumerable<CheckBox> ActionBoxes => ActionsPanel.Children.Cast<CheckBox>();

    /// <summary>Reads the settings as another device may have left them. Until they are known nothing can be changed, as it would overwrite them; what the user changes meanwhile stays on screen until it is saved.</summary>
    private async Task ReadAsync()
    {
        await _asking.WaitAsync();
        try
        {
            await App.State.ReloadSettingsAsync();
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
        finally
        {
            _asking.Release();
        }
        if (_saves == 0)
            Show(App.State.Settings);
    }

    private void Show(UserSettings? settings)
    {
        _showing = true;
        foreach (var box in ActionBoxes)
        {
            box.IsEnabled = settings is not null;
            box.IsChecked = settings?.IsActionVisible((string)box.Tag) ?? true;
        }
        foreach (var toggle in new[] { HistoryToggle, ShareCategoriesToggle, ShareTagsToggle })
            toggle.IsEnabled = settings is not null;
        HistoryToggle.IsOn = settings?.HistoryEnabled ?? true;
        ShareCategoriesToggle.IsOn = settings?.ShareCategories ?? false;
        ShareTagsToggle.IsOn = settings?.ShareTags ?? false;
        _showing = false;
    }

    private async void OnToggled(object sender, RoutedEventArgs e)
    {
        var toggle = (ToggleSwitch)sender;
        if (!_showing)
            await SaveAsync((string)toggle.Tag, toggle.IsOn);
    }

    private async void OnActionClick(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        await SaveAsync(VisibleActions, new Dictionary<string, bool> { [(string)box.Tag] = box.IsChecked == true });
    }

    /// <summary>Saves one setting, after any other being saved, as each save reads and writes them all.</summary>
    private async Task SaveAsync(string key, object value)
    {
        _saves++;
        await _asking.WaitAsync();
        try
        {
            await App.State.SaveSettingAsync(key, value);
            StatusBar.Clear();
        }
        catch (Exception ex)
        {
            TellOutcome(StatusBar, InfoBarSeverity.Error, Strings.Format("Settings_NotSaved", Failure.Describe(ex)));
        }
        finally
        {
            _asking.Release();
        }
        if (--_saves == 0)
            Show(App.State.Settings);
    }
}
