using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace LinkManager2.Settings;

/// <summary>The parts of the settings, each a row that opens its page and gets the focus back when that page closes.</summary>
public sealed partial class SettingsPage : SubPage
{
    private readonly List<SettingsSection> _sections =
    [
        Section<AccountPage>("\uE77B", "Settings_AccountHeading.Text", "Settings_AccountSummary"),
        Section<AppearancePage>("\uE790", "Settings_AppearanceHeading.Text", "Settings_AppearanceSummary"),
        Section<LinksPage>("\uE71B", "Settings_LinksHeading.Text", "Settings_LinksSummary"),
        Section<SystemPage>("\uE770", "Settings_DeviceHeading.Text", "Settings_DeviceSummary"),
        Section<AboutPage>("\uE946", "Settings_AboutHeading.Text", "Settings_AboutSummary"),
    ];

    private SettingsSection _opened;

    public SettingsPage()
    {
        InitializeComponent();
        _opened = _sections[0];
        SectionsList.ItemsSource = _sections;
    }

    private static SettingsSection Section<TPage>(string glyph, string titleKey, string summaryKey) =>
        new(typeof(TPage), glyph, Strings.Get(titleKey), Strings.Get(summaryKey));

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.NavigationMode != NavigationMode.Back)
            _opened = _sections[0];
    }

    protected override void FocusOnArrival() => SectionsList.FocusRow(_opened);

    private void OnSectionClick(object sender, ItemClickEventArgs e)
    {
        _opened = (SettingsSection)e.ClickedItem;
        App.MainWindow.Open(_opened.Page);
    }
}
