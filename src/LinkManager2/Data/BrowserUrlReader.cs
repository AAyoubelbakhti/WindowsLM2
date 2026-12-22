using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace LinkManager2.Data;

public static class BrowserUrlReader
{
    private static readonly string[] AddressBarFragments =
    {
        "address and search bar",
        "barra de direcciones",
        "search with",
        "address bar",
        "barra de búsqueda",
    };

    private static readonly string[] AddressBarAutomationIds =
    {
        "urlbar-input",
        "view_1022",
        "omnibox",
        "addressEditBox",
    };

    public sealed record Capture(string Url, string? Title);

    public static Capture? TryCapture(IntPtr hwnd = default)
    {
        try
        {
            if (hwnd == IntPtr.Zero) hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;

            var root = AutomationElement.FromHandle(hwnd);
            if (root is null) return null;

            var parts = root.FindAll(TreeScope.Descendants, AddressBarsAndPages).Cast<AutomationElement>().ToList();
            var title = BrowserAddress.TitleOf(root.Current.Name);
            if (FindPage(parts.Where(part => part.Current.ControlType == ControlType.Document)) is { } page)
                return page with { Title = string.IsNullOrWhiteSpace(page.Title) ? title : page.Title };
            var shown = ReadAddressBar(parts.Where(part => part.Current.ControlType == ControlType.Edit));
            return string.IsNullOrEmpty(shown) ? null : new Capture(shown, title);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("browser url capture", ex);
            return null;
        }
    }

    private static readonly Condition AddressBarsAndPages = new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)
    );

    /// <summary>The page in sight, the largest when it has others inside. It says its address as it is, which the bar shows cut short; null when none does.</summary>
    private static Capture? FindPage(IEnumerable<AutomationElement> pages) =>
        pages
            .Where(page => !page.Current.IsOffscreen)
            .OrderByDescending(page => page.Current.BoundingRectangle is { IsEmpty: false } box ? box.Width * box.Height : 0)
            .Select(ReadPage)
            .FirstOrDefault(page => page is not null);

    private static Capture? ReadPage(AutomationElement page) =>
        page.TryGetCurrentPattern(ValuePattern.Pattern, out var value)
        && BrowserAddress.OfPage(((ValuePattern)value).Current.Value) is { } address
            ? new Capture(address, page.Current.Name)
            : null;

    private static string? ReadAddressBar(IEnumerable<AutomationElement> edits)
    {
        if (FindAddressBar(edits) is not var (bar, trusted)) return null;
        if (!bar.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern)) return null;
        var shown = ((ValuePattern)pattern).Current.Value;
        return trusted || LooksLikeUrl(shown) ? BrowserAddress.Complete(shown) : null;
    }

    private static (AutomationElement Bar, bool Trusted)? FindAddressBar(IEnumerable<AutomationElement> edits)
    {
        AutomationElement? best = null;
        var bestTop = int.MaxValue;
        foreach (var edit in edits)
        {
            var automationId = edit.Current.AutomationId ?? string.Empty;
            foreach (var id in AddressBarAutomationIds)
            {
                if (automationId.Equals(id, StringComparison.OrdinalIgnoreCase))
                    return (edit, true);
            }

            var name = edit.Current.Name ?? string.Empty;
            foreach (var frag in AddressBarFragments)
            {
                if (name.Contains(frag, StringComparison.OrdinalIgnoreCase))
                    return (edit, false);
            }

            var top = (int)edit.Current.BoundingRectangle.Top;
            if (top < bestTop) { bestTop = top; best = edit; }
        }
        return best is null ? null : (best, false);
    }

    private static bool LooksLikeUrl(string value)
    {
        var v = value.Trim();
        if (v.Length == 0 || v.Contains(' ')) return false;
        if (Uri.TryCreate(v, UriKind.Absolute, out var abs)
            && (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps))
            return true;
        return v.Contains('.');
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
