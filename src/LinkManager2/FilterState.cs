using System.Globalization;
using LinkManager2.Data;

namespace LinkManager2;

public enum FilterType { All, Url, Path }

public enum SortKey
{
    AlphaAsc,
    AlphaDesc,
    DateDesc,
    DateAsc,
    UsageDesc,
    CategoryAsc,
}

/// <summary>What the list shows and in which order. They are sorted as the language of Windows does.</summary>
public sealed class FilterState
{

    public string Search { get; set; } = string.Empty;
    public FilterType Type { get; set; } = FilterType.All;
    public string? CategoryId { get; set; }
    public string? TagId { get; set; }
    public bool FavoritesOnly { get; set; }
    public bool BrokenOnly { get; set; }
    public SortKey Sort { get; set; } = SortKey.AlphaAsc;

    public int ActiveCount
    {
        get
        {
            var n = 0;
            if (Type != FilterType.All) n++;
            if (CategoryId is not null) n++;
            if (TagId is not null) n++;
            if (FavoritesOnly) n++;
            if (BrokenOnly) n++;
            return n;
        }
    }

    /// <summary>The items that pass the filters, in their order. <paramref name="hasTag"/> tells whether an item has a tag, both by id.</summary>
    public IEnumerable<Item> Apply(
        IEnumerable<Item> items,
        IReadOnlyDictionary<string, string> categoryNames,
        Func<string, string, bool> hasTag
    )
    {
        var search = Search.Trim();
        var type = Type == FilterType.Url ? ItemTypes.Url : ItemTypes.Path;
        return InOrder(
            items.Where(i =>
                (
                    search.Length == 0
                    || Matches(i.Title, search)
                    || Matches(i.Value, search)
                    || Matches(i.Description ?? string.Empty, search)
                )
                && (Type == FilterType.All || i.Type == type)
                && (CategoryId is null || i.CategoryId == CategoryId)
                && (TagId is null || hasTag(i.Id, TagId))
                && (!FavoritesOnly || i.IsFavorite)
                && (!BrokenOnly || i.LinkStatus == LinkStatuses.Broken)
            ),
            categoryNames
        );
    }

    private IEnumerable<Item> InOrder(IEnumerable<Item> items, IReadOnlyDictionary<string, string> categoryNames)
    {
        var words = StringComparer.CurrentCultureIgnoreCase;
        return Sort switch
        {
            SortKey.AlphaDesc => items.OrderByDescending(i => i.Title, words),
            SortKey.DateDesc => items.OrderByDescending(i => i.CreatedAt),
            SortKey.DateAsc => items.OrderBy(i => i.CreatedAt),
            SortKey.UsageDesc => items.OrderByDescending(i => i.UsageCount),
            SortKey.CategoryAsc => items
                .OrderBy(i => categoryNames.GetValueOrDefault(i.CategoryId ?? string.Empty, string.Empty), words)
                .ThenBy(i => i.Title, words),
            _ => items.OrderBy(i => i.Title, words),
        };
    }

    /// <summary>Whether <paramref name="text"/> has <paramref name="search"/> in it, whatever their accents and capitals, those a language takes for other letters included, as the ñ.</summary>
    public static bool Matches(string text, string search) =>
        CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            text,
            search,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace
        ) >= 0;

    public FilterState Clone() => new()
    {
        Search = Search,
        Type = Type,
        CategoryId = CategoryId,
        TagId = TagId,
        FavoritesOnly = FavoritesOnly,
        BrokenOnly = BrokenOnly,
        Sort = Sort,
    };
}
