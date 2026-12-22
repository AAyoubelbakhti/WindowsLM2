using System.Text.RegularExpressions;

namespace LinkManager2.Data;

/// <summary>What a link points to: its address, ready to open, and whether it is a page or a path.</summary>
public sealed record LinkTarget(string Value, string Type);

/// <summary>Reads what the user writes or copies as a link.</summary>
public static partial class Validation
{
    [GeneratedRegex(@"^(https?|ftp|file)://\S", RegexOptions.IgnoreCase)]
    private static partial Regex WithScheme();

    [GeneratedRegex(@"^(?:~?/|\.{1,2}/|[a-z]:/|content://)|\\", RegexOptions.IgnoreCase)]
    private static partial Regex PathShape();

    [GeneratedRegex(
        @"^(?:(?:[\p{L}\p{N}_](?:[\p{L}\p{N}_-]{0,61}[\p{L}\p{N}_])?\.)+(?:\p{L}{2,}|xn--[a-z0-9-]+)|(?<local>localhost|\d{1,3}(?:\.\d{1,3}){3}))(?::\d{1,5})?(?:[/?#]\S*)?$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex HostAlone();

    /// <summary>
    /// The link in <paramref name="text"/>, without the quotes Windows puts around a copied path; null when it is neither a
    /// page nor a path. An address with no scheme gets https://, or http:// in the local network, where there is seldom
    /// anything else. The website and the app for Android follow the same rule.
    /// </summary>
    public static LinkTarget? Parse(string? text)
    {
        var value = text?.Trim().Trim('"').Trim() ?? string.Empty;
        if (value.Length == 0)
            return null;
        if (WithScheme().IsMatch(value))
            return new LinkTarget(value, ItemTypes.Url);
        if (PathShape().IsMatch(value))
            return new LinkTarget(value, ItemTypes.Path);
        var host = HostAlone().Match(value);
        if (!host.Success)
            return null;
        var scheme = host.Groups["local"].Success ? "http" : "https";
        return new LinkTarget($"{scheme}://{value}", ItemTypes.Url);
    }
}
