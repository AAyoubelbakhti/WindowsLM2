namespace LinkManager2.Settings;

/// <summary>The notices of what the app is built on, in a read-only text the screen reader goes through line by line.</summary>
public sealed partial class LicensesPage : SubPage
{
    private const string Notices = "Assets/ThirdPartyNotices.txt";

    public LicensesPage()
    {
        InitializeComponent();
        NoticesBox.Text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, Notices));
    }
}
