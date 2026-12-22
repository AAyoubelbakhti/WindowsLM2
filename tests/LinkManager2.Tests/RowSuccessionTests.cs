using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public class RowSuccessionTests
{
    [Theory]
    [InlineData("b", "a c", "c")]
    [InlineData("c", "a b", "b")]
    [InlineData("a", "c", "c")]
    [InlineData("b", "", null)]
    public void TheNextRowTakesThePlaceOfTheOneThatLeaves(string lost, string staying, string? expected) =>
        Assert.Equal(
            expected,
            RowSuccession.Of(["a", "b", "c"], lost, staying.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet())
        );
}
