using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LinkManager2.Data;

/// <summary>An item as a file has it, with its category and tags by name, all of them trimmed as the app saves them.</summary>
public sealed record ParsedItem(string Title, string Value, string Type, string? Category)
{
    public string? Notes { get; init; }
    public bool IsFavorite { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
}

public sealed record ParsedData(IReadOnlyList<string> Categories, IReadOnlyList<ParsedItem> Items);

/// <summary>Reads the files the app imports: what it exports itself, and the JSON and the database of the first LinkManager.</summary>
public static class ImportReader
{
    private const string LegacyCategories = "__user_defined_categories__";

    /// <exception cref="UserMessageException">The text is not a file the app knows.</exception>
    public static ParsedData ReadJson(string text)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw Unknown();
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw Unknown();
            if (root.TryGetProperty("items", out _) || root.TryGetProperty("categories", out _))
                return ReadExport(root);
            var legacy = ReadLegacy(root);
            return legacy.Items.Count > 0 || legacy.Categories.Count > 0 ? legacy : throw Unknown();
        }
    }

    private static UserMessageException Unknown() => new(Strings.Get("Import_UnknownJsonFormat"));

    private static ParsedData ReadExport(JsonElement root)
    {
        var items = new List<ParsedItem>();
        foreach (var item in ArrayIn(root, "items"))
        {
            if (TextIn(item, "title") is not { } title || TextIn(item, "value") is not { } value)
                continue;
            var type = TypeOf(TextIn(item, "type"));
            items.Add(
                new ParsedItem(title, ValueOf(value, type), type, TextIn(item, "category"))
                {
                    Notes = TextIn(item, "description"),
                    IsFavorite = item.TryGetProperty("favorite", out var favorite) && favorite.ValueKind == JsonValueKind.True,
                    Tags = TextsIn(item, "tags"),
                }
            );
        }
        return new ParsedData(TextsIn(root, "categories"), items);
    }

    /// <summary>The first LinkManager kept its items by title, each an address or an object with its address or path and its categories. A file with anything else is of another app.</summary>
    /// <exception cref="UserMessageException">The file is of another app.</exception>
    private static ParsedData ReadLegacy(JsonElement root)
    {
        var items = new List<ParsedItem>();
        foreach (var entry in root.EnumerateObject().Where(e => e.Name.Trim().Length > 0 && e.Name != LegacyCategories))
        {
            var title = entry.Name.Trim();
            if (entry.Value.ValueKind == JsonValueKind.String)
            {
                if (Validation.Parse(entry.Value.GetString()) is { } link)
                    items.Add(new ParsedItem(title, link.Value, link.Type, null));
            }
            else if (entry.Value.ValueKind != JsonValueKind.Object || !HasTarget(entry.Value))
                throw Unknown();
            else if (TextIn(entry.Value, "url") is { } url)
                items.Add(new ParsedItem(title, ValueOf(url, ItemTypes.Url), ItemTypes.Url, LegacyCategoryOf(entry.Value)));
            else if (TextIn(entry.Value, "path") is { } path)
                items.Add(new ParsedItem(title, path, ItemTypes.Path, LegacyCategoryOf(entry.Value)));
        }
        return new ParsedData(TextsIn(root, LegacyCategories), items);
    }

    private static bool HasTarget(JsonElement item) => item.TryGetProperty("url", out _) || item.TryGetProperty("path", out _);

    private static string? LegacyCategoryOf(JsonElement item) =>
        TextIn(item, "categories") ?? TextsIn(item, "categories").FirstOrDefault();

    /// <summary>What an item points to, an address as the app opens it. A path, or an address the app does not know, stays as the file has it, so that no link another app saved is lost.</summary>
    private static string ValueOf(string value, string type) =>
        type == ItemTypes.Url && Validation.Parse(value) is { Type: ItemTypes.Url } link ? link.Value : value;

    private static string TypeOf(string? type) => type == ItemTypes.Path ? ItemTypes.Path : ItemTypes.Url;

    /// <summary>The text of a property, or null when it is not one or is empty.</summary>
    private static string? TextIn(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
        && value.GetString()?.Trim() is { Length: > 0 } text
            ? text
            : null;

    private static IEnumerable<JsonElement> ArrayIn(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];

    private static List<string> TextsIn(JsonElement element, string property) =>
        [
            .. ArrayIn(element, property)
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!.Trim())
                .Where(text => text.Length > 0),
        ];

    public static ParsedData ReadSqlite(string path)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ConnectionString
        );
        connection.Open();
        using var command = connection.CreateCommand();

        var categories = new Dictionary<long, string>();
        command.CommandText = "SELECT id, name FROM categories";
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                if (TextAt(reader, 1) is { } name)
                    categories[reader.GetInt64(0)] = name;

        var items = new List<ParsedItem>();
        command.CommandText = "SELECT title, value, type, category_id FROM items";
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                if (TextAt(reader, 0) is { } title && TextAt(reader, 1) is { } value)
                {
                    var type = TypeOf(TextAt(reader, 2));
                    items.Add(
                        new ParsedItem(
                            title,
                            ValueOf(value, type),
                            type,
                            reader.IsDBNull(3) ? null : categories.GetValueOrDefault(reader.GetInt64(3))
                        )
                    );
                }
        return new ParsedData([.. categories.Values.Distinct()], items);
    }

    /// <summary>The text in a column, trimmed, or null when there is none.</summary>
    private static string? TextAt(SqliteDataReader reader, int column) =>
        !reader.IsDBNull(column) && reader.GetString(column).Trim() is { Length: > 0 } text ? text : null;
}
