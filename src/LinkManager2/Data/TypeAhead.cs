using System.Globalization;
using System.Text;

namespace LinkManager2.Data;

/// <summary>Finds rows by the initial of their title.</summary>
public static class TypeAhead
{
    /// <summary>The next title after <paramref name="current"/>, or from the start when it is negative, that begins with <paramref name="initial"/>, going round; null when none does.</summary>
    public static int? Next(IReadOnlyList<string> titles, int current, char initial)
    {
        for (var offset = 1; offset <= titles.Count; offset++)
        {
            var index = (Math.Max(current, -1) + offset) % titles.Count;
            if (titles[index].Length > 0 && InitialOf(titles[index]) == initial)
                return index;
        }
        return null;
    }

    /// <summary>
    /// The first character of a title in upper case without its diacritics, so accented initials and Ñ match the key of
    /// their letter. Only letters are decomposed, as a surrogate or a noncharacter such as U+FFFE cannot be.
    /// </summary>
    private static char InitialOf(string title)
    {
        var upper = char.ToUpperInvariant(title[0]);
        if (char.IsAscii(upper) || !char.IsLetter(upper))
            return upper;
        foreach (var part in upper.ToString().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark)
                return char.ToUpperInvariant(part);
        return upper;
    }
}
