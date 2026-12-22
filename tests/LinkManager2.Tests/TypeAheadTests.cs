using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public class TypeAheadTests
{
    private static readonly string[] Titles = ["Alba", "abeto", "Ñandú", "Éter", "🚀 Cohete", "\uFFFE", "", "7 maravillas"];

    [Theory]
    [InlineData(-1, 'A', 0)]
    [InlineData(0, 'A', 1)]
    [InlineData(1, 'A', 0)]
    [InlineData(-1, 'N', 2)]
    [InlineData(0, 'E', 3)]
    [InlineData(0, '7', 7)]
    [InlineData(0, 'C', null)]
    public void ALetterGoesToTheNextTitleThatStartsWithIt(int current, char initial, int? expected) =>
        Assert.Equal(expected, TypeAhead.Next(Titles, current, initial));

    [Fact]
    public void AnEmptyListHasNowhereToGo() => Assert.Null(TypeAhead.Next([], -1, 'A'));
}
