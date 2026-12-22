using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public class FilterStateTests
{
    private static readonly Dictionary<string, string> Categories = new() { ["c1"] = "Ocio", ["c2"] = "Álbumes" };

    private static readonly Item[] Items =
    [
        Of("Zapatos", category: "c1"),
        Of("Ñandú", favorite: true),
        Of("Órbita", ItemTypes.Path, "c2"),
        Of("nube", notes: "Canción del día"),
        Of("Abeto", category: "c2", status: "broken"),
    ];

    private static Item Of(
        string title,
        string type = ItemTypes.Url,
        string? category = null,
        string? notes = null,
        bool favorite = false,
        string? status = null
    ) =>
        new()
        {
            Id = title,
            Title = title,
            Value = $"https://{title.Length}.test",
            Type = type,
            CategoryId = category,
            Description = notes,
            IsFavorite = favorite,
            LinkStatus = status,
        };

    private static string Shown(FilterState filters) =>
        string.Join(" ", filters.Apply(Items, Categories, (item, tag) => item == tag).Select(i => i.Title));

    [Fact]
    public void AccentedTitlesGoWhereTheLanguagePutsThem()
    {
        Assert.Equal("Abeto nube Ñandú Órbita Zapatos", InSpanish(() => Shown(new FilterState())));
        Assert.Equal(
            "Zapatos Órbita Ñandú nube Abeto",
            InSpanish(() => Shown(new FilterState { Sort = SortKey.AlphaDesc }))
        );
        Assert.Equal(
            "nube Ñandú Abeto Órbita Zapatos",
            InSpanish(() => Shown(new FilterState { Sort = SortKey.CategoryAsc }))
        );
    }

    [Theory]
    [InlineData("ORBITA", "Órbita")]
    [InlineData("  nandu ", "Ñandú")]
    [InlineData("cancion", "nube")]
    [InlineData("https://7", "Zapatos")]
    [InlineData("nada de esto", "")]
    public void ASearchLooksAtTheTitleTheAddressAndTheNotesWhateverTheAccents(string search, string expected) =>
        Assert.Equal(expected, Shown(new FilterState { Search = search }));

    [Fact]
    public void EachFilterLeavesOnlyItsItems()
    {
        Assert.Equal("Órbita", Shown(new FilterState { Type = FilterType.Path }));
        Assert.Equal("Zapatos", Shown(new FilterState { CategoryId = "c1" }));
        Assert.Equal("nube", Shown(new FilterState { TagId = "nube" }));
        Assert.Equal("Ñandú", Shown(new FilterState { FavoritesOnly = true }));
        Assert.Equal("Abeto", Shown(new FilterState { BrokenOnly = true }));
    }

    private static string InSpanish(Func<string> action)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new("es-ES");
        try
        {
            return action();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }
}
