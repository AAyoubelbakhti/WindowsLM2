namespace LinkManager2.Data;

/// <summary>Which row takes the place of one that leaves the list.</summary>
public static class RowSuccession
{
    /// <summary>The first row after <paramref name="lost"/> that stays, else the last one before it, else null.</summary>
    public static string? Of(IReadOnlyList<string> before, string lost, IReadOnlySet<string> staying)
    {
        var at = before.ToList().IndexOf(lost);
        return before.Skip(at + 1).FirstOrDefault(staying.Contains)
            ?? before.Take(Math.Max(at, 0)).LastOrDefault(staying.Contains);
    }
}
