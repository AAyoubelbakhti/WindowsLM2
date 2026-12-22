using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2;

/// <summary>Has the screen reader say what the page shows without moving the focus.</summary>
internal static class Announcer
{
    /// <summary>Says <paramref name="text"/> after what is being said, in place of any earlier message of <paramref name="source"/> still waiting.</summary>
    public static void Say(this FrameworkElement source, string text) =>
        FrameworkElementAutomationPeer
            .CreatePeerForElement(source)
            ?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.CurrentThenMostRecent,
                text,
                source.Name
            );

    /// <summary>Shows <paramref name="text"/> in the bar and says it. The bar says itself only as it opens, so while it is open the next messages are said here.</summary>
    public static void Tell(this InfoBar bar, InfoBarSeverity severity, string text)
    {
        var wasOpen = bar.IsOpen;
        bar.Visibility = Visibility.Visible;
        bar.Severity = severity;
        bar.Title = text;
        bar.IsOpen = true;
        if (wasOpen)
            bar.Say(text);
    }

    /// <summary>Takes the bar away without a word: closing it would have the screen reader say so.</summary>
    public static void Clear(this InfoBar bar) => bar.Visibility = Visibility.Collapsed;

    /// <summary>Shows <paramref name="text"/> in a line of status, which the screen reader follows as a live region.</summary>
    public static void Tell(this TextBlock line, string text)
    {
        line.Text = text;
        FrameworkElementAutomationPeer
            .CreatePeerForElement(line)
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
