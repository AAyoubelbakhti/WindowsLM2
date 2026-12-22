using LinkManager2.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinkManager2.Tests;

public class ImportReaderTests
{
    [Fact]
    public void AnExportKeepsTheNotesTheTagsAndTheFavorite()
    {
        var parsed = ImportReader.ReadJson(
            """
            {"format":"linkmanager-export","categories":["Trabajo"],"items":[
              {"title":"a","value":"https://a.test","type":"url","description":"notas","category":"Trabajo","tags":["t",3],"favorite":true},
              {"title":"b","value":"C:\\b","type":"path"},
              {"title":"","value":"https://c.test"}, 7]}
            """
        );
        Assert.Equal(["Trabajo"], parsed.Categories);
        Assert.Equal(2, parsed.Items.Count);
        var first = parsed.Items[0];
        Assert.Equal(("notas", true, "Trabajo"), (first.Notes, first.IsFavorite, first.Category));
        Assert.Equal(["t"], first.Tags);
        Assert.Equal(ItemTypes.Path, parsed.Items[1].Type);
    }

    [Fact]
    public void TheFileOfTheFirstLinkManagerIsRead()
    {
        var parsed = ImportReader.ReadJson(
            """
            {"__user_defined_categories__":["Ocio"],"a":"https://a.test","b":{"url":"b.test","categories":["Ocio","Otra"]},"c":{"path":"C:\\c","categories":"Ocio"}}
            """
        );
        Assert.Equal(["Ocio"], parsed.Categories);
        Assert.Equal([null, "Ocio", "Ocio"], parsed.Items.Select(i => i.Category));
        Assert.Equal("https://b.test", parsed.Items[1].Value);
        Assert.Equal(ItemTypes.Path, parsed.Items[2].Type);
    }

    [Fact]
    public void WhatAnotherAppSavedStaysAsItIsAndAnAddressGetsItsScheme()
    {
        var parsed = ImportReader.ReadJson(
            """
            {"items":[{"title":"a","value":"leer.md","type":"path"},{"title":"b","value":"mailto:ana@a.test","type":"url"},{"title":"c","value":"a.test/x","type":"url"}]}
            """
        );
        Assert.Equal(["leer.md", "mailto:ana@a.test", "https://a.test/x"], parsed.Items.Select(i => i.Value));
    }

    [Fact]
    public void NamesAreReadAsTheAppSavesThem()
    {
        var parsed = ImportReader.ReadJson(
            """
            {"categories":[" Work ","  "],"items":[{"title":" Foo ","value":"https://a.test","category":"Work ","tags":[" t "," "]}]}
            """
        );
        Assert.Equal(["Work"], parsed.Categories);
        var item = Assert.Single(parsed.Items);
        Assert.Equal(("Foo", "Work"), (item.Title, item.Category));
        Assert.Equal(["t"], item.Tags);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("{}")]
    [InlineData("""{"name":"my-app","version":"1.0","description":"A package of something else"}""")]
    [InlineData("""{"name":"my-app","main":"index.js","scripts":{"build":"tsc"},"files":["dist"]}""")]
    public void AnythingElseIsRefusedWithAMessage(string text) =>
        Assert.Throws<UserMessageException>(() => ImportReader.ReadJson(text));

    [Fact]
    public void ADatabaseIsReadWhateverItsPathHas()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lm; {Guid.NewGuid():N}.db");
        var target = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString;
        using (var connection = new SqliteConnection(target))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE categories (id INTEGER, name TEXT);
                CREATE TABLE items (title TEXT, value TEXT, type TEXT, category_id INTEGER);
                INSERT INTO categories VALUES (1, 'Trabajo');
                INSERT INTO items VALUES ('a', 'https://a.test', NULL, 1), ('b', 'C:\b', 'path', NULL), ('c', 'c.test', 'url', NULL);
                """;
            command.ExecuteNonQuery();
        }
        var parsed = ImportReader.ReadSqlite(path);
        File.Delete(path);
        Assert.Equal(["Trabajo", null, null], parsed.Items.Select(i => i.Category));
        Assert.Equal([ItemTypes.Url, ItemTypes.Path, ItemTypes.Url], parsed.Items.Select(i => i.Type));
        Assert.Equal(["https://a.test", "C:\\b", "https://c.test"], parsed.Items.Select(i => i.Value));
    }
}
