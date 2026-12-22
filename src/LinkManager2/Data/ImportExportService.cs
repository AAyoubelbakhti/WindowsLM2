using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace LinkManager2.Data;

/// <summary>What became of the items of a file: those added, those left out because their title was there already, and those that wait on this device to be sent, with what else the user should know.</summary>
public readonly record struct ImportResult(int Added, int Skipped, int Waiting, string Notes)
{
    public string Describe() =>
        string.Join(
            ' ',
            new[]
            {
                Strings.Format("Actions_Imported", Added, Skipped),
                Waiting == 0 ? string.Empty : Strings.Format("Actions_ImportWaiting", Waiting),
                Notes,
            }.Where(text => text.Length > 0)
        );
}

/// <summary>Reads the items of a file into the account, and writes those of the account to one.</summary>
public static class ImportExportService
{
    public static async Task<ImportResult> ImportFileAsync(AppState state, string path)
    {
        var parsed = await ReadAsync(path);
        var archived = await RefreshAsync(state);
        var categories = await EnsureAsync(
            parsed.Categories.Concat(parsed.Items.Select(i => i.Category)),
            state.Categories.Select(c => (c.Id, c.Name)),
            async name => (await state.AddCategoryAsync(name)).Id
        );
        var tags = await EnsureAsync(
            parsed.Items.SelectMany(i => i.Tags),
            state.Tags.Select(t => (t.Id, t.Name)),
            async name => (await state.AddTagAsync(name)).Id
        );

        var titles = state.Items.Concat(archived).Select(i => i.Title).ToHashSet();
        var changes = new List<ItemChange>();
        foreach (var item in parsed.Items)
        {
            if (!titles.Add(item.Title))
                continue;
            var category = item.Category is null ? null : categories.GetValueOrDefault(item.Category);
            changes.Add(
                new InsertChange(
                    ItemData.New(new ItemFields(item.Title, item.Value, item.Type, category, item.Notes)) with
                    {
                        IsFavorite = item.IsFavorite,
                    },
                    [.. item.Tags.Where(tags.ContainsKey).Select(t => tags[t]).Distinct()]
                )
            );
        }
        var notes = await state.SettleAsync(changes);
        if (!state.Auth.IsAuthenticated)
            throw new NoSessionException();
        var waiting = state.WaitingItems();
        var left = changes.Count(c => waiting.Contains(c.ItemId));
        return new ImportResult(changes.Count - left, parsed.Items.Count - changes.Count, left, notes);
    }

    /// <exception cref="UserMessageException">The file cannot be read, or is not one the app knows.</exception>
    private static async Task<ParsedData> ReadAsync(string path)
    {
        try
        {
            return path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? ImportReader.ReadJson(await File.ReadAllTextAsync(path))
                : ImportReader.ReadSqlite(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            Diagnostics.Log("read import file", ex);
            throw new UserMessageException(Strings.Get("Import_Unreadable"));
        }
    }

    /// <summary>Brings the lists up to date, so nothing already in the account is added again, and returns the archived items, whose titles are taken too. Without connection it goes with what there is.</summary>
    private static async Task<IReadOnlyList<Item>> RefreshAsync(AppState state)
    {
        try
        {
            await state.ReloadAllAsync();
            return await state.AskAsync(r => r.ListArchivedAsync());
        }
        catch (Exception ex) when (SyncErrors.Of(ex) == SyncProblem.Offline)
        {
            Diagnostics.Log("refresh before import", ex);
            return [];
        }
    }

    /// <summary>The ids of <paramref name="wanted"/> by name, making those that are not in <paramref name="existing"/>.</summary>
    private static async Task<Dictionary<string, string>> EnsureAsync(
        IEnumerable<string?> wanted,
        IEnumerable<(string Id, string Name)> existing,
        Func<string, Task<string>> create
    )
    {
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, name) in existing)
            ids.TryAdd(name, id);
        foreach (var name in wanted)
            if (!string.IsNullOrWhiteSpace(name) && !ids.ContainsKey(name))
                ids[name] = await create(name);
        return ids;
    }

    public static async Task ExportJsonAsync(AppState state, string path)
    {
        var categories = state.Categories.ToDictionary(c => c.Id, c => c.Name);
        var tags = state.Tags.ToDictionary(t => t.Id, t => t.Name);
        var payload = new
        {
            format = "linkmanager-export",
            version = 1,
            exported_at = DateTime.UtcNow.ToString("O"),
            user_email = state.Auth.UserEmail,
            categories = categories.Values,
            items = state.Items.Select(i => new
            {
                title = i.Title,
                value = i.Value,
                type = i.Type,
                description = i.Description,
                category = i.CategoryId is null ? null : categories.GetValueOrDefault(i.CategoryId),
                tags = state.TagsOf(i.Id).Where(tags.ContainsKey).Select(id => tags[id]),
                favorite = i.IsFavorite,
                created_at = i.CreatedAt?.ToString("O"),
            }),
        };
        var text = JsonSerializer.Serialize(payload, Indented);
        await Task.Run(() => AtomicFile.WriteText(path, text));
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
}
