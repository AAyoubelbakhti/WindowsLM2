using LinkManager2.Data;

namespace LinkManager2.Tests;

/// <summary>A server in memory with the rules of the real one: titles are unique, categories exist, and it can be out of reach.</summary>
internal sealed class FakeItemServer : IItemServer
{
    private const string Category = "work";

    public Dictionary<string, Item> Rows { get; } = [];
    public Dictionary<string, List<string>> Tags { get; } = [];

    /// <summary>What the next requests throw, one each; a null lets one through.</summary>
    public Queue<Exception?> Failures { get; } = [];

    public bool Offline { get; set; }

    /// <summary>Runs while a list is being read, after its answer is made.</summary>
    public Func<Task>? DuringList { get; set; }

    /// <summary>Runs once while an item is being added or edited, before the server decides whether it takes it.</summary>
    public Func<Task>? DuringWrite { get; set; }

    /// <summary>Runs while an item is being added, before the answer comes back.</summary>
    public Action? DuringInsert { get; set; }

    public async Task<IReadOnlyList<Item>> ListAsync(CancellationToken ct = default)
    {
        Enter();
        var answer = Rows.Values.Where(i => i.ArchivedAt is null).Select(i => ItemData.Of(i).ToItem(i.UserId)).ToList();
        if (DuringList is { } during)
        {
            DuringList = null;
            await during();
        }
        return answer;
    }

    public async Task InsertAsync(Item item, CancellationToken ct = default)
    {
        Enter();
        await WriteAsync();
        if (Rows.ContainsKey(item.Id))
            return;
        CheckTitle(item.Id, item.Title);
        CheckCategory(item.CategoryId);
        Rows[item.Id] = ItemData.Of(item).ToItem(item.UserId);
        DuringInsert?.Invoke();
    }

    private async Task WriteAsync()
    {
        if (DuringWrite is not { } during)
            return;
        DuringWrite = null;
        await during();
    }

    public Task AddItemTagsAsync(string itemId, IReadOnlyCollection<string> tagIds, CancellationToken ct = default)
    {
        Enter();
        Tags[itemId] = [.. Tags.GetValueOrDefault(itemId, []).Union(tagIds)];
        return Task.CompletedTask;
    }

    public async Task UpdateAsync(string id, ItemFields fields, CancellationToken ct = default)
    {
        Enter();
        await WriteAsync();
        var row = Rows.GetValueOrDefault(id) ?? throw new ItemGoneException();
        CheckTitle(id, fields.Title);
        CheckCategory(fields.CategoryId);
        row.Title = fields.Title;
        row.Value = fields.Value;
        row.CategoryId = fields.CategoryId;
        row.Description = fields.Description;
    }

    public Task DeleteAsync(string id, CancellationToken ct = default)
    {
        Enter();
        Rows.Remove(id);
        return Task.CompletedTask;
    }

    public Task ArchiveAsync(string id, bool archived, CancellationToken ct = default)
    {
        Enter();
        (Rows.GetValueOrDefault(id) ?? throw new ItemGoneException()).ArchivedAt = archived ? DateTime.UtcNow : null;
        return Task.CompletedTask;
    }

    public Task SetFavoriteAsync(string id, bool isFavorite, CancellationToken ct = default)
    {
        Enter();
        (Rows.GetValueOrDefault(id) ?? throw new ItemGoneException()).IsFavorite = isFavorite;
        return Task.CompletedTask;
    }

    private void Enter()
    {
        if (Offline)
            throw new HttpRequestException("no network");
        if (Failures.TryDequeue(out var failure) && failure is not null)
            throw failure;
    }

    private void CheckTitle(string id, string title)
    {
        if (Rows.Values.Any(i => i.Id != id && i.Title == title))
            throw ServerAnswer.Of(409, "23505");
    }

    private static void CheckCategory(string? category)
    {
        if (category is not null and not Category)
            throw ServerAnswer.Of(409, "23503");
    }
}
