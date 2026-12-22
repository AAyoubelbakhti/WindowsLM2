using System.Text.RegularExpressions;

namespace LinkManager2.Data;

/// <summary>What the bar and the title of a browser say of the page it shows.</summary>
internal static partial class BrowserAddress
{
    /// <summary>What stands between the title of the page and the name of the browser.</summary>
    private static readonly string[] TitleSeparators = [" - ", " — ", " – "];

    [GeneratedRegex("^[a-z]:/", RegexOptions.IgnoreCase)]
    private static partial Regex File();

    [GeneratedRegex("^(?:https?://|chrome://|edge://|about:)", RegexOptions.IgnoreCase)]
    private static partial Regex Whole();

    /// <summary>The address of a page to keep, given what it says of itself: a file of this device by its path, and null for a page of the browser itself.</summary>
    public static string? OfPage(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var whole)
        && (whole.IsFile || whole.Scheme == Uri.UriSchemeHttp || whole.Scheme == Uri.UriSchemeHttps)
            ? whole.IsFile ? whole.LocalPath : address
            : null;

    /// <summary>The address of a bar that reads <paramref name="shown"/>, with the start it most likely has.</summary>
    public static string Complete(string shown)
    {
        var address = shown.Trim();
        if (address.Length == 0 || Whole().IsMatch(address))
            return address;
        if (File().IsMatch(address))
            return Uri.UnescapeDataString(address).Replace('/', '\\');
        return Validation.Parse(address)?.Value ?? $"https://{address}";
    }

    /// <summary>The title of the page in that of its window, which ends with the name of the browser.</summary>
    public static string? TitleOf(string? window)
    {
        if (string.IsNullOrWhiteSpace(window))
            return null;
        var end = TitleSeparators.Max(separator => window.LastIndexOf(separator, StringComparison.Ordinal));
        return (end > 0 ? window[..end] : window).Trim();
    }
}
