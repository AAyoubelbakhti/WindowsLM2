namespace LinkManager2.Data;

/// <summary>The items of the signed-in user on the server, as the queue of changes needs them.</summary>
public interface IItemServer
{
    /// <summary>Every item that is not archived.</summary>
    Task<IReadOnlyList<Item>> ListAsync(CancellationToken ct = default);

    /// <summary>Adds <paramref name="item"/> with the id it brings; one already there with that id stays as it is, so asking twice is harmless.</summary>
    Task InsertAsync(Item item, CancellationToken ct = default);

    /// <summary>Puts these tags on the item, besides those it has, except those that no longer exist.</summary>
    Task AddItemTagsAsync(string itemId, IReadOnlyCollection<string> tagIds, CancellationToken ct = default);

    /// <exception cref="ItemGoneException">The item no longer exists.</exception>
    Task UpdateAsync(string id, ItemFields fields, CancellationToken ct = default);

    Task DeleteAsync(string id, CancellationToken ct = default);

    /// <exception cref="ItemGoneException">The item no longer exists.</exception>
    Task ArchiveAsync(string id, bool archived, CancellationToken ct = default);

    /// <exception cref="ItemGoneException">The item no longer exists.</exception>
    Task SetFavoriteAsync(string id, bool isFavorite, CancellationToken ct = default);
}

/// <summary>What the user writes of an item, trimmed; empty notes are none.</summary>
public sealed record ItemFields
{
    public ItemFields(string title, string value, string type, string? categoryId, string? description)
    {
        Title = title.Trim();
        Value = value.Trim();
        Type = type;
        CategoryId = categoryId;
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }

    /// <summary>What <paramref name="item"/> is once these are written on it.</summary>
    public ItemData WriteOn(ItemData item) =>
        item with
        {
            Title = Title,
            Value = Value,
            Type = Type,
            CategoryId = CategoryId,
            Description = Description,
        };

    public string Title { get; init; }
    public string Value { get; }
    public string Type { get; }
    public string? CategoryId { get; init; }
    public string? Description { get; }
}
