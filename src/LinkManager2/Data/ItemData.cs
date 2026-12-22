namespace LinkManager2.Data;

/// <summary>Everything the app knows of an item, in the form it is kept on this device.</summary>
public sealed record ItemData
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string Type { get; init; } = ItemTypes.Url;
    public string? CategoryId { get; init; }
    public string? DeviceId { get; init; }
    public string? Platform { get; init; }
    public string? Description { get; init; }
    public string? FaviconUrl { get; init; }
    public string? SiteName { get; init; }
    public int UsageCount { get; init; }
    public bool IsFavorite { get; init; }
    public string? LinkStatus { get; init; }
    public int? LinkHttpCode { get; init; }
    public DateTime? LinkCheckedAt { get; init; }
    public DateTime? CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    public static ItemData Of(Item item) =>
        new()
        {
            Id = item.Id,
            Title = item.Title,
            Value = item.Value,
            Type = item.Type,
            CategoryId = item.CategoryId,
            DeviceId = item.DeviceId,
            Platform = item.Platform,
            Description = item.Description,
            FaviconUrl = item.FaviconUrl,
            SiteName = item.SiteName,
            UsageCount = item.UsageCount,
            IsFavorite = item.IsFavorite,
            LinkStatus = item.LinkStatus,
            LinkHttpCode = item.LinkHttpCode,
            LinkCheckedAt = item.LinkCheckedAt,
            CreatedAt = item.CreatedAt,
            UpdatedAt = item.UpdatedAt,
        };

    /// <summary>A new item with what the user wrote, under an id of its own from the start.</summary>
    public static ItemData New(ItemFields fields) =>
        new()
        {
            Id = Guid.NewGuid().ToString(),
            Title = fields.Title,
            Value = fields.Value,
            Type = fields.Type,
            CategoryId = fields.CategoryId,
            Description = fields.Description,
            Platform = "windows",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

    public Item ToItem(string userId) =>
        new()
        {
            Id = Id,
            UserId = userId,
            Title = Title,
            Value = Value,
            Type = Type,
            CategoryId = CategoryId,
            DeviceId = DeviceId,
            Platform = Platform,
            Description = Description,
            FaviconUrl = FaviconUrl,
            SiteName = SiteName,
            UsageCount = UsageCount,
            IsFavorite = IsFavorite,
            LinkStatus = LinkStatus,
            LinkHttpCode = LinkHttpCode,
            LinkCheckedAt = LinkCheckedAt,
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt,
        };
}
