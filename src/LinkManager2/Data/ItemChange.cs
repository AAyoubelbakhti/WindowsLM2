using System.Text.Json;
using System.Text.Json.Serialization;

namespace LinkManager2.Data;

/// <summary>A change to an item, as it waits on disk to be sent. Sending one twice leaves the server as sending it once.</summary>
public abstract record ItemChange
{
    [JsonIgnore]
    public abstract string ItemId { get; }

    /// <summary>The title it gives the item, or null when it gives none.</summary>
    [JsonIgnore]
    public virtual string? Title => null;

    /// <summary>Makes the change on the server.</summary>
    public abstract Task SendAsync(IItemServer server, string userId);

    /// <summary>Makes the change on <paramref name="items"/>, those the app shows; again on top of itself it changes nothing.</summary>
    public abstract void ApplyTo(List<Item> items, string userId);

    /// <summary>The change with its title followed by <paramref name="number"/>, if it gives one.</summary>
    public virtual ItemChange Retitled(int number) => this;

    /// <summary>The change without its category, or null when it names none.</summary>
    public virtual ItemChange? WithoutCategory() => null;

    /// <summary>One change that leaves the item as this one and <paramref name="later"/> do, or null when there is none.</summary>
    public virtual ItemChange? Then(ItemChange later) => null;

    /// <summary>Puts in the place of an item of <paramref name="items"/>, if it is there, what <paramref name="change"/> makes of it; the item itself stays as it was for any other list that has it.</summary>
    protected static void Replace(List<Item> items, string id, Func<ItemData, ItemData> change)
    {
        var at = items.FindIndex(i => i.Id == id);
        if (at >= 0)
            items[at] = change(ItemData.Of(items[at])).ToItem(items[at].UserId);
    }

    protected static string NumberedTitle(string title, int number) => $"{title} ({number})";
}

/// <summary>Adds an item with its tags: a new one, which the server dates, as the clock of this device may be wrong, or one deleted that it <paramref name="Restores"/> with the date it had.</summary>
public sealed record InsertChange(ItemData Item, IReadOnlyList<string> TagIds, bool Restores = false) : ItemChange
{
    public override string ItemId => Item.Id;

    public override string Title => Item.Title;

    public override async Task SendAsync(IItemServer server, string userId)
    {
        var item = Item.ToItem(userId);
        if (!Restores)
            item.CreatedAt = null;
        await server.InsertAsync(item);
        if (TagIds.Count > 0)
            await server.AddItemTagsAsync(Item.Id, TagIds);
    }

    public override void ApplyTo(List<Item> items, string userId)
    {
        var at = items.FindIndex(i => i.Id == Item.Id);
        if (at < 0)
            items.Add(Item.ToItem(userId));
        else
            items[at] = Item.ToItem(userId);
    }

    public override ItemChange Retitled(int number) =>
        this with
        {
            Item = Item with { Title = NumberedTitle(Item.Title, number) },
        };

    public override ItemChange? WithoutCategory() =>
        Item.CategoryId is null ? null : this with { Item = Item with { CategoryId = null } };

    public override ItemChange? Then(ItemChange later) =>
        later switch
        {
            UpdateChange { Fields: var fields } => this with
            {
                Item = fields.WriteOn(Item),
            },
            FavoriteChange { IsFavorite: var favorite } => this with
            {
                Item = Item with { IsFavorite = favorite },
            },
            _ => null,
        };
}

/// <summary>Replaces what the user wrote of an item. The last one sent wins over what another device wrote.</summary>
public sealed record UpdateChange(string Id, ItemFields Fields) : ItemChange
{
    public override string ItemId => Id;

    public override string Title => Fields.Title;

    public override Task SendAsync(IItemServer server, string userId) => server.UpdateAsync(Id, Fields);

    public override void ApplyTo(List<Item> items, string userId) => Replace(items, Id, Fields.WriteOn);

    public override ItemChange Retitled(int number) =>
        this with
        {
            Fields = Fields with { Title = NumberedTitle(Fields.Title, number) },
        };

    public override ItemChange? WithoutCategory() =>
        Fields.CategoryId is null ? null : this with { Fields = Fields with { CategoryId = null } };

    public override ItemChange? Then(ItemChange later) => later as UpdateChange;
}

/// <summary>Deletes an item for good.</summary>
public sealed record DeleteChange(string Id) : ItemChange
{
    public override string ItemId => Id;

    public override Task SendAsync(IItemServer server, string userId) => server.DeleteAsync(Id);

    public override void ApplyTo(List<Item> items, string userId) => items.RemoveAll(i => i.Id == Id);
}

/// <summary>Archives an item, or brings back the archived <paramref name="Restored"/>.</summary>
public sealed record ArchiveChange(string Id, bool Archived, ItemData? Restored = null) : ItemChange
{
    public override string ItemId => Id;

    public override Task SendAsync(IItemServer server, string userId) => server.ArchiveAsync(Id, Archived);

    public override void ApplyTo(List<Item> items, string userId)
    {
        if (Archived)
            items.RemoveAll(i => i.Id == Id);
        else if (Restored is not null && items.All(i => i.Id != Id))
            items.Add(Restored.ToItem(userId));
    }
}

/// <summary>Marks an item as a favorite, or no longer as one.</summary>
public sealed record FavoriteChange(string Id, bool IsFavorite) : ItemChange
{
    public override string ItemId => Id;

    public override Task SendAsync(IItemServer server, string userId) => server.SetFavoriteAsync(Id, IsFavorite);

    public override void ApplyTo(List<Item> items, string userId) =>
        Replace(items, Id, item => item with { IsFavorite = IsFavorite });
}

/// <summary>Writes the changes for the queue on disk and reads them back, those of earlier versions included.</summary>
public static class ItemChangeFormat
{
    private const string Insert = "insert";
    private const string Update = "update";
    private const string Delete = "delete";
    private const string Archive = "archive";
    private const string Favorite = "favorite";

    /// <summary>How versions up to 1.10.2 wrote a new item, with no id.</summary>
    private const string LegacyAdd = "add";

    public static (string Op, string Payload) Write(ItemChange change) =>
        change switch
        {
            InsertChange c => (Insert, JsonSerializer.Serialize(c)),
            UpdateChange c => (Update, JsonSerializer.Serialize(FlatUpdate.Of(c))),
            DeleteChange c => (Delete, JsonSerializer.Serialize(c)),
            ArchiveChange c => (Archive, JsonSerializer.Serialize(c)),
            FavoriteChange c => (Favorite, JsonSerializer.Serialize(c)),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

    /// <summary>The change kept as <paramref name="op"/> and <paramref name="payload"/>, or null when this version does not understand it.</summary>
    public static ItemChange? Read(string op, string payload)
    {
        try
        {
            return op switch
            {
                Insert => JsonSerializer.Deserialize<InsertChange>(payload),
                Update => JsonSerializer.Deserialize<FlatUpdate>(payload)?.ToChange(),
                Delete => JsonSerializer.Deserialize<DeleteChange>(payload),
                Archive => JsonSerializer.Deserialize<ArchiveChange>(payload),
                Favorite => JsonSerializer.Deserialize<FavoriteChange>(payload),
                LegacyAdd => JsonSerializer.Deserialize<FlatAdd>(payload)?.ToChange(),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="op"/> gets its id as it is read, so it has to be written again to keep it.</summary>
    public static bool IsLegacy(string op) => op == LegacyAdd;

    private sealed record FlatAdd(
        string Title,
        string Value,
        string Type,
        string? CategoryId,
        List<string>? TagIds = null,
        string? Description = null
    )
    {
        public InsertChange ToChange() =>
            new(ItemData.New(new ItemFields(Title, Value, Type, CategoryId, Description)), TagIds ?? []);
    }

    private sealed record FlatUpdate(
        string Id,
        string Title,
        string Value,
        string Type,
        string? CategoryId,
        string? Description
    )
    {
        public static FlatUpdate Of(UpdateChange change) =>
            new(
                change.Id,
                change.Fields.Title,
                change.Fields.Value,
                change.Fields.Type,
                change.Fields.CategoryId,
                change.Fields.Description
            );

        public UpdateChange ToChange() =>
            new(Id, new ItemFields(Title, Value, Type, CategoryId, Description));
    }
}
