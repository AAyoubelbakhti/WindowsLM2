using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using LinkManager2.Data;
using Microsoft.Data.Sqlite;

namespace LinkManager2;

/// <summary>What the signed-in user has, shared by every page: the items with their categories and tags, and the settings.</summary>
public sealed class AppState
{
    public AuthService Auth { get; } = new();
    public UserSettings? Settings { get; private set; }

    public IReadOnlyList<Item> Items => _store.Items;
    public IReadOnlyList<Category> Categories => _categories;
    public IReadOnlyList<Tag> Tags => _tags;

    /// <summary>How many changes of the user wait on this device to be sent.</summary>
    public int PendingCount => _store.PendingCount;

    /// <summary>The ids of the items with changes that wait to be sent.</summary>
    public IReadOnlySet<string> WaitingItems() => IdsOf(_ => true);

    /// <summary>The ids of the items the server does not have yet, so nothing but the list can be done with them.</summary>
    public IReadOnlySet<string> UnsentItems() => IdsOf(change => change is InsertChange);

    /// <summary>The ids of the items of the waiting changes that pass <paramref name="filter"/>; none if the disk cannot be read, as the list has to show anyway.</summary>
    private HashSet<string> IdsOf(Func<ItemChange, bool> filter)
    {
        try
        {
            return [.. _store.Waiting().Where(filter).Select(c => c.ItemId)];
        }
        catch (SqliteException ex)
        {
            Diagnostics.Log("read waiting changes", ex);
            return [];
        }
    }

    /// <summary>Whether what this device kept was damaged and had to be left aside, with the changes not sent yet.</summary>
    public bool LostCache => _cache.ReplacesDamaged;

    private readonly LocalCache _cache = LocalCache.Open(
        Path.Combine(DataFolder.Path, "cache.db")
    );
    private readonly ItemsRepository _repo = new();
    private readonly SessionRetry _session;
    private readonly ItemStore _store;
    private readonly HashSet<long> _toldRefused = [];
    private List<Category> _categories = [];
    private List<Tag> _tags = [];
    private Dictionary<string, HashSet<string>> _itemTags = [];
    private bool _deviceRegistered;
    private int _changes;

    private AppState()
    {
        _session = new SessionRetry(RenewSessionAsync);
        _store = new ItemStore(_repo, _cache, () => Auth.CurrentUser?.Id, _session);
        _store.Settled += TellSettled;
        _store.Delayed += () => Delayed?.Invoke();
        Auth.SignedOut += () => SessionEnded?.Invoke();
    }

    /// <summary>Raised when changes have to wait because the server cannot be asked for now.</summary>
    public event Action? Delayed;

    /// <summary>Raised when the server no longer takes the session and gives no other, whatever was being asked.</summary>
    public event Action? SessionEnded;

    private async Task<bool> RenewSessionAsync()
    {
        var renewed = await Auth.TryRefreshSessionAsync();
        if (!renewed)
            SessionEnded?.Invoke();
        return renewed;
    }

    /// <summary>Asks the server for something, once more with a renewed session if it no longer took the one there was.</summary>
    public Task<T> AskAsync<T>(Func<ItemsRepository, Task<T>> request) =>
        _session.RunAsync(() => request(RequireRepository()));

    public Task AskAsync(Func<ItemsRepository, Task> request) => _session.RunAsync(() => request(RequireRepository()));

    /// <summary>What asks the server, while there is someone to ask for: it would answer as to no one, with empty lists.</summary>
    private ItemsRepository RequireRepository() => Auth.IsAuthenticated ? _repo : throw new NoSessionException();

    /// <summary>Asks the website for something with the session of the user, renewed too if needed.</summary>
    public Task<T> AskWebAsync<T>(Func<string, Task<T>> request) =>
        _session.RunAsync(() =>
            request(Auth.CurrentSession?.AccessToken ?? throw new NoSessionException())
        );

    public bool ItemHasTag(string itemId, string tagId) =>
        _itemTags.TryGetValue(itemId, out var tags) && tags.Contains(tagId);

    public IReadOnlyList<string> TagsOf(string itemId) =>
        _itemTags.TryGetValue(itemId, out var tags) ? [.. tags] : [];

    public static (string Url, string Key) LoadConfig()
    {
        var defaults = ReadFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
        var local = ReadFile(Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json"));
        var url = FirstNonEmpty(
            Environment.GetEnvironmentVariable("LM_SUPABASE_URL"),
            local.Url,
            defaults.Url
        );
        var key = FirstNonEmpty(
            Environment.GetEnvironmentVariable("LM_SUPABASE_ANON_KEY"),
            local.Key,
            defaults.Key
        );
        return (url, key);
    }

    public static AppState Create() => new();

    public static Task WaitReadyAsync() => SupabaseClientHolder.Ready;

    public Task SendWaitingAsync() => _store.FlushAsync();

    /// <summary>Sends what was waiting and reads everything again.</summary>
    public async Task SyncAsync()
    {
        await _store.FlushAsync();
        await ReloadAllAsync();
    }

    public async Task ReloadAllAsync()
    {
        await Task.WhenAll(
            _store.ReloadAsync(),
            ReloadCategoriesAsync(),
            ReloadTagsAsync(),
            ReloadSettingsAsync()
        );
        _ = RegisterDeviceOnceAsync();
    }

    private async Task ReloadCategoriesAsync()
    {
        var user = Auth.CurrentUser?.Id;
        var read = await ReadLatestAsync(() => AskAsync(r => r.ListCategoriesAsync()), () => _changes);
        if (user is null || Auth.CurrentUser?.Id != user)
            return;
        _categories = [.. read];
        _cache.SaveCategories(user, _categories);
    }

    /// <summary>Reads something, and again if this app made meanwhile one of the changes that <paramref name="changes"/> counts, as that answer may be from before it.</summary>
    private static async Task<T> ReadLatestAsync<T>(Func<Task<T>> read, Func<int> changes)
    {
        while (true)
        {
            var seen = changes();
            var answer = await read();
            if (seen == changes())
                return answer;
        }
    }

    public Task ReloadItemsAsync() => _store.ReloadAsync();

    public async Task ReloadTagsAsync()
    {
        var user = Auth.CurrentUser?.Id;
        var ((tags, itemTags), sent) = await _store.ReadAsync(() => ReadLatestAsync(ReadTagsAsync, () => _changes));
        if (user is null || Auth.CurrentUser?.Id != user)
            return;
        _tags = [.. tags];
        _itemTags = itemTags
            .GroupBy(t => t.ItemId, t => t.TagId)
            .ToDictionary(g => g.Key, g => g.ToHashSet());
        ShowTagsOf(sent.Concat(_store.Waiting()));
        _cache.SaveTags(user, _tags);
        _cache.SaveItemTags(user, _itemTags);
    }

    private async Task<(IReadOnlyList<Tag>, IReadOnlyList<ItemTag>)> ReadTagsAsync()
    {
        var tags = AskAsync(r => r.ListTagsAsync());
        var itemTags = AskAsync(r => r.ListAllItemTagsAsync());
        await Task.WhenAll(tags, itemTags);
        return (await tags, await itemTags);
    }

    /// <summary>Gives the items added in <paramref name="changes"/> their tags, which the server may not have yet.</summary>
    private void ShowTagsOf(IEnumerable<ItemChange> changes)
    {
        foreach (var added in changes.OfType<InsertChange>().Where(c => c.TagIds.Count > 0))
            _itemTags[added.ItemId] = [.. added.TagIds];
    }

    public async Task ReloadSettingsAsync()
    {
        var user = Auth.CurrentUser?.Id;
        var settings = await ReadLatestAsync(() => AskAsync(r => r.GetSettingsAsync()), () => _changes);
        if (Auth.CurrentUser?.Id == user)
            Settings = settings;
    }

    /// <summary>Creates a category, which every list to choose from has from then on.</summary>
    public async Task<Category> AddCategoryAsync(string name)
    {
        var user = Auth.CurrentUser?.Id;
        var added = await AskAsync(r => r.AddCategoryAsync(name));
        if (Auth.CurrentUser?.Id != user)
            return added;
        _changes++;
        _categories =
        [
            .. _categories
                .Where(c => c.Id != added.Id)
                .Append(added)
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
        return added;
    }

    /// <summary>Creates a tag, which every list to choose from has from then on.</summary>
    public async Task<Tag> AddTagAsync(string name)
    {
        var user = Auth.CurrentUser?.Id;
        var added = await AskAsync(r => r.AddTagAsync(name));
        if (Auth.CurrentUser?.Id != user)
            return added;
        _changes++;
        _tags =
        [
            .. _tags
                .Where(t => t.Id != added.Id)
                .Append(added)
                .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
        return added;
    }

    /// <summary>Saves one of the settings of the account over those it has then, which are the ones known from then on. One made of several goes over those it names alone.</summary>
    public async Task SaveSettingAsync(string key, object value)
    {
        var user = Auth.CurrentUser?.Id;
        var saved = await AskAsync(r =>
            r.SaveSettingsPatchAsync(new Dictionary<string, object?> { [key] = value })
        );
        if (Auth.CurrentUser?.Id != user)
            return;
        _changes++;
        Settings = saved;
    }

    /// <summary>Tells the server of this device, and that the app is in use today, once per account and run.</summary>
    private async Task RegisterDeviceOnceAsync()
    {
        if (_deviceRegistered || Auth.CurrentUser?.Id is not { } user)
            return;
        _deviceRegistered = true;
        _ = Auth.NoteVisitAsync();
        try
        {
            await _repo.RegisterDeviceAsync(
                LocalPreferences.DeviceIdFor(user),
                Environment.MachineName
            );
        }
        catch (Exception ex)
        {
            Diagnostics.Log("register-device", ex);
            _deviceRegistered = false;
        }
    }

    /// <summary>Adds an item with its tags and returns it as it was added.</summary>
    public async Task<(ItemData Item, WriteOutcome Outcome)> AddItemAsync(
        ItemFields fields,
        IReadOnlyList<string> tagIds
    )
    {
        var item = ItemData.New(fields);
        return (item, await ApplyAsync([new InsertChange(item, tagIds)]));
    }

    public Task<WriteOutcome> UpdateItemAsync(string id, ItemFields fields) =>
        _store.ApplyAsync(new UpdateChange(id, fields));

    /// <summary>Makes the <paramref name="changes"/> of an action on the list, or those that undo it.</summary>
    public async Task<WriteOutcome> ApplyAsync(IReadOnlyList<ItemChange> changes)
    {
        var user = Auth.CurrentUser?.Id;
        var outcome = await _store.ApplyAsync(changes);
        if (Auth.CurrentUser?.Id == user)
            ShowTagsOf(changes);
        return outcome;
    }

    /// <summary>
    /// Makes <paramref name="changes"/> that no one is there to correct, as adding the items of a file or bringing back one
    /// deleted: a taken title gets a number and a category that is gone is left out. What cannot go now waits on this
    /// device. Returns what the user should know of it, if anything.
    /// </summary>
    public async Task<string> SettleAsync(IReadOnlyList<ItemChange> changes)
    {
        var user = Auth.CurrentUser?.Id;
        var report = await _store.SettleAsync(changes);
        if (Auth.CurrentUser?.Id == user)
            ShowTagsOf(changes);
        return string.Join(' ', Surprises(report).Select(s => s.Text));
    }

    /// <summary>Tells what became of the changes that were waiting.</summary>
    private void TellSettled(SyncReport report)
    {
        foreach (var (titleKey, text) in Surprises(report))
            Notifications.Show(Strings.Get(titleKey), text);
        if (report.Sent > 0)
            Notifications.Show(
                Strings.Get("State_SyncedTitle"),
                Strings.Count("State_SyncedOne", "State_SyncedMany", report.Sent)
            );
    }

    /// <summary>What did not go as asked, with the text of its title. A change the server keeps refusing is told once, though it is tried again each time.</summary>
    private IEnumerable<(string TitleKey, string Text)> Surprises(SyncReport report)
    {
        if (report.Renamed.Count > 0)
            yield return (
                "State_RenamedTitle",
                report.Renamed.Count == 1
                    ? Strings.Format("State_Renamed", report.Renamed[0])
                    : Strings.Format("State_RenamedMany", report.Renamed.Count)
            );
        if (report.Gone > 0)
            yield return ("State_GoneTitle", Strings.Count("State_GoneOne", "State_GoneMany", report.Gone));
        var refused = report.Refused.Count(p => _toldRefused.Add(p.Id));
        if (refused > 0)
            yield return ("State_RefusedTitle", Strings.Count("State_RefusedOne", "State_RefusedMany", refused));
    }

    /// <summary>Shows the copy on this device until the server answers, if it can be read.</summary>
    public void LoadCached()
    {
        try
        {
            if (Auth.CurrentUser?.Id is { } user)
                LoadCached(user);
        }
        catch (SqliteException ex)
        {
            Diagnostics.Log("load cached", ex);
        }
    }

    private void LoadCached(string user)
    {
        _store.LoadCached();
        if (_categories.Count == 0)
            _categories = _cache.LoadCategories(user);
        if (_tags.Count > 0)
            return;
        _tags = _cache.LoadTags(user);
        _itemTags = _cache.LoadItemTags(user);
        ShowTagsOf(_store.Waiting());
    }

    /// <summary>Whether the user is signing out, which ends whatever was being asked for them.</summary>
    public bool Leaving { get; private set; }

    /// <summary>
    /// Signs out on this device alone, or after the account was deleted, and forgets what it kept of the user, the
    /// changes not sent yet included.
    /// </summary>
    public async Task LeaveAsync()
    {
        Leaving = true;
        var user = Auth.CurrentUser?.Id;
        try
        {
            await RealtimeSync.StopAsync();
            await Auth.SignOutAsync();
        }
        catch (Exception ex)
        {
            Diagnostics.Log("sign-out", ex);
        }
        try
        {
            if (user is not null)
                _cache.Clear(user);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("clear cache", ex);
        }
        Clear();
        Leaving = false;
    }

    /// <summary>Forgets what is in memory of the user, whose changes not sent yet stay on this device for when they come back.</summary>
    public void Clear()
    {
        _store.Clear();
        _categories = [];
        _tags = [];
        _itemTags = [];
        Settings = null;
        _deviceRegistered = false;
    }

    public void Close() => _cache.Dispose();

    /// <summary>Reads Supabase config from a settings file, returning empties on any read/parse
    /// failure so the caller falls back to other sources (and ultimately a visible bootstrap error).</summary>
    private static (string Url, string Key) ReadFile(string path)
    {
        if (!File.Exists(path))
            return ("", "");
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("Supabase", out var sb))
                return ("", "");
            var u = sb.TryGetProperty("Url", out var x) ? x.GetString() ?? "" : "";
            var k = sb.TryGetProperty("AnonKey", out var y) ? y.GetString() ?? "" : "";
            return (u, k);
        }
        catch
        {
            return ("", "");
        }
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v))
                return v;
        return string.Empty;
    }
}
