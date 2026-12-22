using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Supabase.Postgrest;
using Supabase.Postgrest.Interfaces;
using Supabase.Postgrest.Models;
using static Supabase.Postgrest.Constants;

namespace LinkManager2.Data;

public sealed class ItemsRepository : IItemServer
{
    private readonly Supabase.Client _client = SupabaseClientHolder.Client;

    private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>How many rows are asked for at once: the server cuts longer answers short without saying so.</summary>
    private const int PageSize = 1000;

    private string UserId => _client.Auth.CurrentUser?.Id ?? throw new NoSessionException();

    public async Task<IReadOnlyList<Item>> ListAsync(CancellationToken ct = default) =>
        ByName(
            await ReadAllAsync(() => _client.From<Item>().Filter("archived_at", Operator.Is, "null"), "id", i => i.Id, ct),
            i => i.Title
        );

    public async Task<IReadOnlyList<Item>> ListArchivedAsync(CancellationToken ct = default) =>
        ByName(
            await ReadAllAsync(() => _client.From<Item>().Not("archived_at", Operator.Is, "null"), "id", i => i.Id, ct),
            i => i.Title
        );

    private static IReadOnlyList<T> ByName<T>(IEnumerable<T> rows, Func<T, string> name) =>
        [.. rows.OrderBy(name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>
    /// Every row of <paramref name="query"/>, in pages that each start at the last <paramref name="key"/> of the one before,
    /// which <paramref name="column"/> has: rows added or deleted meanwhile neither repeat nor hide any other.
    /// </summary>
    private static async Task<IReadOnlyList<T>> ReadAllAsync<T>(
        Func<IPostgrestTable<T>> query,
        string column,
        Func<T, string> key,
        CancellationToken ct,
        Func<T, object>? identity = null
    )
        where T : BaseModel, new()
    {
        var rows = new List<T>();
        var seen = new HashSet<object>();
        string? last = null;
        while (true)
        {
            var asked = query().Order(column, Ordering.Ascending).Limit(PageSize);
            if (last is not null)
                asked = asked.Filter(column, Operator.GreaterThanOrEqual, last);
            var page = (await asked.Get(ct)).Models;
            rows.AddRange(page.Where(row => seen.Add(identity is null ? key(row) : identity(row))));
            if (page.Count < PageSize || key(page[^1]) == last)
                return rows;
            last = key(page[^1]);
        }
    }

    public Task InsertAsync(Item item, CancellationToken ct = default) =>
        _client
            .From<Item>()
            .Upsert(
                item,
                new QueryOptions
                {
                    OnConflict = "id",
                    DuplicateResolution = QueryOptions.DuplicateResolutionType.IgnoreDuplicates,
                    Returning = QueryOptions.ReturnType.Minimal,
                },
                ct
            );

    public async Task UpdateAsync(string id, ItemFields fields, CancellationToken ct = default)
    {
        var response = await _client
            .From<Item>()
            .Filter("id", Operator.Equals, id)
            .Set(x => x.Title, fields.Title)
            .Set(x => x.Value, fields.Value)
            .Set(x => x.Type, fields.Type)
            .Set(x => x.CategoryId!, fields.CategoryId)
            .Set(x => x.Description!, fields.Description)
            .Update(cancellationToken: ct);
        if (response.Models.Count == 0)
            throw new ItemGoneException();
    }

    public Task DeleteAsync(string id, CancellationToken ct = default) =>
        _client.From<Item>().Filter("id", Operator.Equals, id).Delete(cancellationToken: ct);

    public async Task ArchiveAsync(string id, bool archived, CancellationToken ct = default)
    {
        var response = await _client
            .From<Item>()
            .Filter("id", Operator.Equals, id)
            .Set(x => x.ArchivedAt!, archived ? DateTime.UtcNow : (DateTime?)null)
            .Update(cancellationToken: ct);
        if (response.Models.Count == 0)
            throw new ItemGoneException();
    }

    public async Task SetFavoriteAsync(string id, bool isFavorite, CancellationToken ct = default)
    {
        var response = await _client
            .From<Item>()
            .Filter("id", Operator.Equals, id)
            .Set(x => x.IsFavorite, isFavorite)
            .Update(cancellationToken: ct);
        if (response.Models.Count == 0)
            throw new ItemGoneException();
    }

    public Task BumpUsageAsync(string itemId, CancellationToken ct = default) =>
        _client.Rpc("bump_usage", new Dictionary<string, object> { ["item_id"] = itemId });

    public async Task<IReadOnlyList<Category>> ListCategoriesAsync(CancellationToken ct = default) =>
        ByName(await ReadAllAsync(() => _client.From<Category>(), "id", c => c.Id, ct), c => c.Name);

    public async Task<Category> AddCategoryAsync(string name, CancellationToken ct = default)
    {
        var userId = UserId;
        var cat = new Category { Name = name.Trim(), UserId = userId };
        var response = await _client.From<Category>().Insert(cat, cancellationToken: ct);
        if (response.Models.Count == 0)
            throw new UserMessageException(Strings.Get("Repo_CategoryNotCreated"));
        return response.Models.First();
    }

    public async Task RenameCategoryAsync(string id, string newName, CancellationToken ct = default)
    {
        await _client
            .From<Category>()
            .Filter("id", Operator.Equals, id)
            .Set(x => x.Name, newName.Trim())
            .Update(cancellationToken: ct);
    }

    public async Task DeleteCategoryAsync(string id, CancellationToken ct = default)
    {
        await _client
            .From<Category>()
            .Filter("id", Operator.Equals, id)
            .Delete(cancellationToken: ct);
    }

    public async Task<IReadOnlyList<Tag>> ListTagsAsync(CancellationToken ct = default) =>
        ByName(await ReadAllAsync(() => _client.From<Tag>(), "id", t => t.Id, ct), t => t.Name);

    public async Task<Tag> AddTagAsync(string name, CancellationToken ct = default)
    {
        var userId = UserId;
        var tag = new Tag { Name = name.Trim(), UserId = userId };
        var response = await _client.From<Tag>().Insert(tag, cancellationToken: ct);
        if (response.Models.Count == 0)
            throw new UserMessageException(Strings.Get("Repo_TagNotCreated"));
        return response.Models.First();
    }

    public async Task RenameTagAsync(string id, string newName, CancellationToken ct = default)
    {
        await _client
            .From<Tag>()
            .Filter("id", Operator.Equals, id)
            .Set(x => x.Name, newName.Trim())
            .Update(cancellationToken: ct);
    }

    public async Task DeleteTagAsync(string id, CancellationToken ct = default)
    {
        await _client.From<Tag>().Filter("id", Operator.Equals, id).Delete(cancellationToken: ct);
    }

    public async Task<IReadOnlyList<string>> GetItemTagIdsAsync(
        string itemId,
        CancellationToken ct = default
    )
    {
        var response = await _client
            .From<ItemTag>()
            .Filter("item_id", Operator.Equals, itemId)
            .Get(ct);
        return response.Models.Select(t => t.TagId).ToList();
    }

    public Task<IReadOnlyList<ItemTag>> ListAllItemTagsAsync(CancellationToken ct = default) =>
        ReadAllAsync(() => _client.From<ItemTag>(), "item_id", t => t.ItemId, ct, t => (t.ItemId, t.TagId));

    /// <summary>
    /// Leaves the item with exactly these tags, but those deleted meanwhile. It adds the ones it lacks before taking away
    /// those it should not have, so a failure in between never leaves it without them.
    /// </summary>
    public async Task SetItemTagsAsync(
        string itemId,
        IReadOnlyCollection<string> tagIds,
        CancellationToken ct = default
    )
    {
        var current = await GetItemTagIdsAsync(itemId, ct);
        await AddItemTagsAsync(itemId, [.. tagIds.Except(current)], ct);
        var extra = current.Except(tagIds).ToList();
        if (extra.Count > 0)
            await _client
                .From<ItemTag>()
                .Filter("item_id", Operator.Equals, itemId)
                .Filter("tag_id", Operator.In, extra)
                .Delete(cancellationToken: ct);
    }

    /// <summary>Adds them all at once. The server refuses the lot when one was deleted, as it would one of another user, and only then are they looked up.</summary>
    public async Task AddItemTagsAsync(
        string itemId,
        IReadOnlyCollection<string> tagIds,
        CancellationToken ct = default
    )
    {
        try
        {
            await PutTagsAsync(itemId, tagIds, ct);
        }
        catch (Exception ex) when (SyncErrors.Of(ex) is SyncProblem.Rejected or SyncProblem.MissingReference)
        {
            var existing = (await ListTagsAsync(ct)).Select(t => t.Id);
            await PutTagsAsync(itemId, [.. tagIds.Intersect(existing)], ct);
        }
    }

    private Task PutTagsAsync(string itemId, IReadOnlyCollection<string> tagIds, CancellationToken ct) =>
        tagIds.Count == 0
            ? Task.CompletedTask
            : _client
                .From<ItemTag>()
                .Upsert(
                    [.. tagIds.Select(id => new ItemTag { ItemId = itemId, TagId = id })],
                    new QueryOptions
                    {
                        OnConflict = "item_id,tag_id",
                        DuplicateResolution = QueryOptions.DuplicateResolutionType.IgnoreDuplicates,
                        Returning = QueryOptions.ReturnType.Minimal,
                    },
                    ct
                );

    public async Task<IReadOnlyList<ItemHistoryEntry>> ListHistoryAsync(
        string itemId,
        CancellationToken ct = default
    )
    {
        var response = await _client
            .From<ItemHistoryEntry>()
            .Filter("item_id", Operator.Equals, itemId)
            .Order("changed_at", Ordering.Descending)
            .Limit(100)
            .Get(ct);
        return response.Models;
    }

    private static readonly char[] _shareAlphabet =
        "abcdefghijklmnopqrstuvwxyz0123456789".ToCharArray();

    private static string GenerateShareToken(int length)
    {
        int limit = 256 / _shareAlphabet.Length * _shareAlphabet.Length;
        var sb = new StringBuilder(length);
        while (sb.Length < length)
        {
            foreach (var b in RandomNumberGenerator.GetBytes(length - sb.Length))
                if (b < limit)
                    sb.Append(_shareAlphabet[b % _shareAlphabet.Length]);
        }
        return sb.ToString();
    }

    public async Task<ShareLink> CreateShareLinkAsync(
        string itemId,
        int? expiresInDays,
        CancellationToken ct = default
    )
    {
        var userId = UserId;
        var token = GenerateShareToken(12);

        var link = new ShareLink
        {
            Token = token,
            UserId = userId,
            ItemId = itemId,
            ExpiresAt = expiresInDays.HasValue
                ? DateTime.SpecifyKind(
                    DateTime.UtcNow.AddDays(expiresInDays.Value),
                    DateTimeKind.Utc
                )
                : null,
        };
        var response = await _client.From<ShareLink>().Insert(link, cancellationToken: ct);
        if (response.Models.Count == 0)
            throw new UserMessageException(Strings.Get("Repo_ShareLinkNotCreated"));
        return response.Models.First();
    }

    public async Task<string> CreateShareCollectionAsync(
        string name,
        IReadOnlyList<string> itemIds,
        int? expiresInDays,
        CancellationToken ct = default
    )
    {
        if (itemIds.Count == 0)
            throw new UserMessageException(Strings.Get("Repo_SelectAtLeastOne"));
        if (itemIds.Count > 200)
            throw new UserMessageException(Strings.Get("Repo_MaxLinks"));
        var userId = UserId;
        var token = GenerateShareToken(12);
        var finalName = name.Trim();
        if (finalName.Length > 120)
            finalName = finalName[..120];
        if (finalName.Length == 0)
            finalName = Strings.Get("Repo_DefaultCollectionName");

        var collection = new ShareCollection
        {
            Token = token,
            UserId = userId,
            Name = finalName,
            ExpiresAt = expiresInDays.HasValue
                ? DateTime.SpecifyKind(
                    DateTime.UtcNow.AddDays(expiresInDays.Value),
                    DateTimeKind.Utc
                )
                : null,
        };
        await _client.From<ShareCollection>().Insert(collection, cancellationToken: ct);

        try
        {
            var rows = itemIds
                .Select(
                    (id, i) =>
                        new ShareCollectionItem
                        {
                            CollectionToken = token,
                            ItemId = id,
                            Position = i,
                        }
                )
                .ToList();
            await _client.From<ShareCollectionItem>().Insert(rows, cancellationToken: ct);
        }
        catch
        {
            try
            {
                await _client
                    .From<ShareCollection>()
                    .Filter("token", Operator.Equals, token)
                    .Delete(cancellationToken: ct);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("share-collection rollback failed", ex);
            }
            throw;
        }
        return token;
    }

    public async Task<IReadOnlyList<ShareLink>> ListShareLinksAsync(CancellationToken ct = default)
    {
        var response = await _client
            .From<ShareLink>()
            .Order("created_at", Ordering.Descending)
            .Get(ct);
        return response.Models;
    }

    public async Task RevokeShareLinkAsync(string token, CancellationToken ct = default)
    {
        await _client
            .From<ShareLink>()
            .Filter("token", Operator.Equals, token)
            .Delete(cancellationToken: ct);
    }

    public async Task<IReadOnlyList<ShareCollection>> ListShareCollectionsAsync(
        CancellationToken ct = default
    )
    {
        var response = await _client.From<ShareCollection>().Get(ct);
        return response.Models;
    }

    public async Task RevokeShareCollectionAsync(string token, CancellationToken ct = default)
    {
        await _client
            .From<ShareCollectionItem>()
            .Filter("collection_token", Operator.Equals, token)
            .Delete(cancellationToken: ct);
        await _client
            .From<ShareCollection>()
            .Filter("token", Operator.Equals, token)
            .Delete(cancellationToken: ct);
    }

    public async Task RegisterDeviceAsync(
        string deviceId,
        string name,
        CancellationToken ct = default
    )
    {
        var userId = UserId;
        var device = new Device
        {
            Id = deviceId,
            UserId = userId,
            Name = name,
            Platform = "windows",
            AppVersion = App.Version,
            LastSeenAt = DateTime.UtcNow,
        };
        await _client.From<Device>().Upsert(device, cancellationToken: ct);
    }

    /// <summary>Keeps with the item what the server found in its page; the notes only while the user has written none.</summary>
    public async Task SaveMetadataAsync(string itemId, MetadataResult metadata, CancellationToken ct = default)
    {
        var site = _client
            .From<Item>()
            .Filter("id", Operator.Equals, itemId)
            .Set(x => x.SiteName!, metadata.SiteName);
        if (metadata.FaviconUrl is { } icon && (icon.StartsWith("https://") || icon.StartsWith("http://")))
            site = site.Set(x => x.FaviconUrl!, icon);
        await site.Update(cancellationToken: ct);
        if (metadata.Description is { } notes)
            await _client
                .From<Item>()
                .Filter("id", Operator.Equals, itemId)
                .Filter("description", Operator.Is, "null")
                .Set(x => x.Description!, notes)
                .Update(cancellationToken: ct);
    }

    public async Task<Profile?> GetProfileAsync(CancellationToken ct = default)
    {
        var userId = SupabaseClientHolder.Client.Auth.CurrentUser?.Id;
        if (userId is null)
            return null;
        var response = await _client.From<Profile>().Filter("id", Operator.Equals, userId).Get(ct);
        return response.Models.FirstOrDefault();
    }

    public async Task UpdateDisplayNameAsync(string displayName, CancellationToken ct = default)
    {
        var userId = UserId;
        await _client
            .From<Profile>()
            .Filter("id", Operator.Equals, userId)
            .Set(x => x.DisplayName!, displayName.Trim())
            .Update(cancellationToken: ct);
    }

    public async Task<UserSettings?> GetSettingsAsync(CancellationToken ct = default)
    {
        var userId = SupabaseClientHolder.Client.Auth.CurrentUser?.Id;
        if (userId is null)
            return null;
        var response = await _client
            .From<UserSettings>()
            .Filter("user_id", Operator.Equals, userId)
            .Get(ct);
        return response.Models.FirstOrDefault();
    }

    /// <summary>The setting <paramref name="value"/> over the one <paramref name="saved"/>: when both are made of several, those it does not name stay, as the web has some this app does not.</summary>
    private static JsonElement Merged(JsonElement saved, JsonElement value)
    {
        if (saved.ValueKind != JsonValueKind.Object || value.ValueKind != JsonValueKind.Object)
            return value;
        var parts = saved.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        foreach (var part in value.EnumerateObject())
            parts[part.Name] = part.Value;
        return JsonSerializer.SerializeToElement(parts);
    }

    /// <summary>
    /// Read-merge-upsert of the per-user settings JSON. Concurrency note: the fresh read
    /// happens immediately before the upsert to keep the race window minimal, but two
    /// clients patching at once are still last-writer-wins for the whole document; a truly
    /// atomic per-key merge would need a server-side RPC (jsonb merge) in the database.
    /// Returns the settings as they were saved.
    /// </summary>
    public async Task<UserSettings> SaveSettingsPatchAsync(
        IDictionary<string, object?> patch,
        CancellationToken ct = default
    )
    {
        var current = await GetSettingsAsync(ct);
        var merged = new Dictionary<string, JsonElement>();
        if (current?.Data.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in current.Data.EnumerateObject())
                merged[prop.Name] = prop.Value.Clone();
        }
        foreach (var (k, v) in patch)
        {
            var value = JsonSerializer.SerializeToElement(v);
            merged[k] = merged.TryGetValue(k, out var saved) ? Merged(saved, value) : value;
        }

        var data = JsonSerializer.SerializeToElement(merged);
        var userId = UserId;

        var supaUrl = SupabaseClientHolder.SupabaseUrl;
        var supaKey = SupabaseClientHolder.AnonKey;
        var session =
            _client.Auth.CurrentSession?.AccessToken
            ?? throw new NoSessionException();

        var payload = new { user_id = userId, data };
        using var req = new HttpRequestMessage(
            HttpMethod.Post,
            $"{supaUrl}/rest/v1/settings?on_conflict=user_id"
        )
        {
            Content = JsonContent.Create(payload),
        };
        req.Headers.TryAddWithoutValidation("apikey", supaKey);
        req.Headers.Authorization = new("Bearer", session);
        req.Headers.TryAddWithoutValidation(
            "Prefer",
            "resolution=merge-duplicates,return=minimal"
        );

        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return new UserSettings { UserId = userId, Data = data };
    }
}
