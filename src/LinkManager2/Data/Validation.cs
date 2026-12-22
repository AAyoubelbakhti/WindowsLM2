using System.Text.RegularExpressions;

namespace LinkManager2.Data;

/// <summary>What a link points to: its address, ready to open, and whether it is a page or a path.</summary>
public sealed record LinkTarget(string Value, string Type);

/// <summary>Reads what the user writes or copies as a link.</summary>
public static partial class Validation
{
    [GeneratedRegex(@"^(https?|ftp|file)://\S", RegexOptions.IgnoreCase)]
    private static partial Regex WithScheme();

    [GeneratedRegex(
        @"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,}(?::\d+)?(?:[/?#]\S*)?$",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex DomainAlone();

    /// <summary>The link in <paramref name="text"/>, without the quotes Windows puts around a copied path and with https:// before an address that has no scheme; null when it is neither a page nor a path.</summary>
    public static LinkTarget? Parse(string? text)
    {
        var value = text?.Trim().Trim('"').Trim() ?? string.Empty;
        if (value.Length == 0)
            return null;
        if (WithScheme().IsMatch(value))
            return new LinkTarget(value, ItemTypes.Url);
        if (value.Contains('\\') || Path.Exists(value))
            return new LinkTarget(value, ItemTypes.Path);
        return DomainAlone().IsMatch(value) ? new LinkTarget($"https://{value}", ItemTypes.Url) : null;
    }
}
