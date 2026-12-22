using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LinkManager2.Data;

/// <summary>A change waiting in the queue, under the number that orders it.</summary>
public sealed record PendingChange(long Id, ItemChange Change);

/// <summary>
/// What this device keeps of each user: a copy of their lists, to show without connection, and the queue of changes
/// not sent yet. Everything goes under the id of its user, so a second account never sees or sends what is of the first.
/// </summary>
public sealed class LocalCache : IDisposable
{
    private const string Items = "items";
    private const string Categories = "categories";
    private const string Tags = "tags";
    private const string ItemTags = "item_tags";

    private const int Corrupt = 11;
    private const int NotADatabase = 26;

    private readonly SqliteConnection _conn;

    private LocalCache(SqliteConnection conn) => _conn = conn;

    /// <summary>Whether it started empty because the one there was damaged, with whatever was not sent yet.</summary>
    public bool ReplacesDamaged { get; private set; }

    /// <summary>Opens the file at <paramref name="path"/>. One that is damaged is set aside, as it would keep the app from starting; any other failure, as a full disk, is thrown with the file as it was.</summary>
    public static LocalCache Open(string path)
    {
        try
        {
            return Connect(path);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is Corrupt or NotADatabase)
        {
            Diagnostics.Log("cache unreadable, set aside", ex);
            File.Move(path, $"{path}.unreadable-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
            var cache = Connect(path);
            cache.ReplacesDamaged = true;
            return cache;
        }
    }

    private static LocalCache Connect(string path)
    {
        var conn = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString
        );
        try
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check(1)";
            if (cmd.ExecuteScalar() is not "ok")
                throw new SqliteException("The database is damaged", Corrupt);
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS snapshots (
                    user_id TEXT NOT NULL,
                    list TEXT NOT NULL,
                    json TEXT NOT NULL,
                    PRIMARY KEY (user_id, list)
                );
                CREATE TABLE IF NOT EXISTS pending_ops (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    user_id TEXT NOT NULL DEFAULT '',
                    op TEXT NOT NULL,
                    payload TEXT NOT NULL,
                    created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
                );
                DROP TABLE IF EXISTS items_cache;
                """;
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('pending_ops') WHERE name = 'user_id'";
            if (cmd.ExecuteScalar() is 0L)
            {
                cmd.CommandText = "ALTER TABLE pending_ops ADD COLUMN user_id TEXT NOT NULL DEFAULT ''";
                cmd.ExecuteNonQuery();
            }
            return new LocalCache(conn);
        }
        catch
        {
            conn.Dispose();
            throw;
        }
    }

    public void SaveItems(string userId, IEnumerable<Item> items) =>
        SaveList(userId, Items, items.Select(ItemData.Of));

    public void SaveCategories(string userId, IEnumerable<Category> categories) =>
        SaveList(userId, Categories, categories.Select(c => new NamedData(c.Id, c.Name)));

    public void SaveTags(string userId, IEnumerable<Tag> tags) =>
        SaveList(userId, Tags, tags.Select(t => new NamedData(t.Id, t.Name)));

    public void SaveItemTags(string userId, IReadOnlyDictionary<string, HashSet<string>> tagsOfItems) =>
        SaveList(userId, ItemTags, tagsOfItems.Select(e => new ItemTagsData(e.Key, [.. e.Value])));

    public List<Item> LoadItems(string userId) =>
        LoadList<ItemData>(userId, Items).ConvertAll(i => i.ToItem(userId));

    public List<Category> LoadCategories(string userId) =>
        LoadList<NamedData>(userId, Categories).ConvertAll(c => new Category { Id = c.Id, Name = c.Name });

    public List<Tag> LoadTags(string userId) =>
        LoadList<NamedData>(userId, Tags).ConvertAll(t => new Tag { Id = t.Id, Name = t.Name });

    public Dictionary<string, HashSet<string>> LoadItemTags(string userId) =>
        LoadList<ItemTagsData>(userId, ItemTags).ToDictionary(e => e.ItemId, e => e.TagIds.ToHashSet());

    /// <summary>Keeps a copy of a list, if it can be written: what it is a copy of has been read all the same.</summary>
    private void SaveList<T>(string userId, string list, IEnumerable<T> rows)
    {
        try
        {
            Execute(
                "INSERT OR REPLACE INTO snapshots (user_id, list, json) VALUES ($uid, $list, $json)",
                ("$uid", userId),
                ("$list", list),
                ("$json", JsonSerializer.Serialize(rows))
            );
        }
        catch (SqliteException ex)
        {
            Diagnostics.Log($"cache list {list} not saved", ex);
        }
    }

    private List<T> LoadList<T>(string userId, string list)
    {
        using var cmd = Command(
            "SELECT json FROM snapshots WHERE user_id = $uid AND list = $list",
            ("$uid", userId),
            ("$list", list)
        );
        if (cmd.ExecuteScalar() is not string json)
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<T>>(json) ?? [];
        }
        catch (JsonException ex)
        {
            Diagnostics.Log($"cache list {list} unreadable", ex);
            return [];
        }
    }

    /// <summary>Adds the changes at the end of the user's queue, all or none, and returns them with their numbers.</summary>
    public IReadOnlyList<PendingChange> Enqueue(string userId, IReadOnlyList<ItemChange> changes)
    {
        using var transaction = _conn.BeginTransaction();
        var queued = new List<PendingChange>();
        foreach (var change in changes)
        {
            var (op, payload) = ItemChangeFormat.Write(change);
            using var cmd = Command(
                "INSERT INTO pending_ops (user_id, op, payload) VALUES ($uid, $op, $payload) RETURNING id",
                ("$uid", userId),
                ("$op", op),
                ("$payload", payload)
            );
            queued.Add(new PendingChange((long)cmd.ExecuteScalar()!, change));
        }
        transaction.Commit();
        return queued;
    }

    /// <summary>The user's queue, in order. Changes of earlier versions get their id here, for good; one no version of the app can read is dropped.</summary>
    public IReadOnlyList<PendingChange> ReadPending(string userId)
    {
        var rows = new List<(long Id, string Op, string Payload)>();
        using (
            var cmd = Command(
                "SELECT id, op, payload FROM pending_ops WHERE user_id = $uid ORDER BY id",
                ("$uid", userId)
            )
        )
        using (var reader = cmd.ExecuteReader())
            while (reader.Read())
                rows.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));

        var pending = new List<PendingChange>();
        foreach (var (id, op, payload) in rows)
        {
            if (ItemChangeFormat.Read(op, payload) is not { } change)
            {
                Diagnostics.Log($"pending change {id} unreadable", new FormatException(op));
                DeletePending(id);
                continue;
            }
            if (ItemChangeFormat.IsLegacy(op))
                RewritePending(id, change);
            pending.Add(new PendingChange(id, change));
        }
        return pending;
    }

    private void RewritePending(long id, ItemChange change)
    {
        var (op, payload) = ItemChangeFormat.Write(change);
        Execute(
            "UPDATE pending_ops SET op = $op, payload = $payload WHERE id = $id",
            ("$op", op),
            ("$payload", payload),
            ("$id", id)
        );
    }

    public bool IsPending(long id)
    {
        using var cmd = Command("SELECT EXISTS (SELECT 1 FROM pending_ops WHERE id = $id)", ("$id", id));
        return cmd.ExecuteScalar() is 1L;
    }

    public void DeletePending(long id) => Execute("DELETE FROM pending_ops WHERE id = $id", ("$id", id));

    /// <summary>Forgets everything of the user, the changes not sent yet included.</summary>
    public void Clear(string userId) =>
        Execute(
            "DELETE FROM snapshots WHERE user_id = $uid; DELETE FROM pending_ops WHERE user_id = $uid;",
            ("$uid", userId)
        );

    private void Execute(string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = Command(sql, parameters);
        cmd.ExecuteNonQuery();
    }

    private SqliteCommand Command(string sql, params (string Name, object Value)[] parameters)
    {
        var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    public void Dispose() => _conn.Dispose();

    private sealed record NamedData(string Id, string Name);

    private sealed record ItemTagsData(string ItemId, string[] TagIds);
}
