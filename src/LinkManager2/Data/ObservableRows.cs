using System.Collections.ObjectModel;

namespace LinkManager2.Data;

/// <summary>Brings a list on screen up to date without emptying it.</summary>
public static class ObservableRows
{
    /// <summary>
    /// Turns <paramref name="rows"/> into <paramref name="next"/> with single removes, moves and inserts. It is never
    /// cleared: refilling it while rows are selected or a screen reader is reading them can leave WinUI asking for rows
    /// that no longer exist, which closes the app; rows that stay also keep the keyboard focus. One row that goes down
    /// is moved alone, instead of every row it leaves behind.
    /// </summary>
    public static void Become<T>(this ObservableCollection<T> rows, IReadOnlyList<T> next)
    {
        var keep = new HashSet<T>(next);
        for (var i = rows.Count - 1; i >= 0; i--)
            if (!keep.Contains(rows[i]))
                rows.RemoveAt(i);
        for (var i = 0; i < next.Count; i++)
        {
            var at = rows.IndexOf(next[i]);
            if (at == i)
                continue;
            if (at == i + 1)
                rows.Move(i, Math.Min(IndexIn(next, rows[i]), rows.Count - 1));
            else if (at > i)
                rows.Move(at, i);
            else
                rows.Insert(i, next[i]);
        }
    }

    private static int IndexIn<T>(IReadOnlyList<T> list, T row)
    {
        for (var i = 0; i < list.Count; i++)
            if (EqualityComparer<T>.Default.Equals(list[i], row))
                return i;
        return list.Count - 1;
    }
}
