using System.Collections.ObjectModel;
using System.Collections.Specialized;
using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public class ObservableRowsTests
{
    [Theory]
    [InlineData("abc", "abc", 0)]
    [InlineData("abc", "ac", 1)]
    [InlineData("ac", "abc", 1)]
    [InlineData("abcd", "dabc", 1)]
    [InlineData("abcd", "bcda", 1)]
    [InlineData("abcd", "acbd", 1)]
    [InlineData("ab", "bca", 2)]
    [InlineData("abcdef", "fbdace", 4)]
    [InlineData("abc", "xyz", 6)]
    [InlineData("", "ab", 2)]
    [InlineData("ab", "", 2)]
    public void OnlyTheRowsThatChangeMove(string before, string after, int steps)
    {
        var rows = new ObservableCollection<char>(before);
        var seen = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, e) => seen.Add(e.Action);
        rows.Become(after.ToList());
        Assert.Equal(after, string.Concat(rows));
        Assert.Equal(steps, seen.Count);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, seen);
    }
}
