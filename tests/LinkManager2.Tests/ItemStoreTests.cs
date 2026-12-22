using System.Reflection;
using LinkManager2.Data;
using Microsoft.Data.Sqlite;
using Supabase.Postgrest.Attributes;
using Xunit;

namespace LinkManager2.Tests;

/// <summary>The changes made to the items, against a server in memory and the real queue on disk.</summary>
public sealed class ItemStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"lm-{Guid.NewGuid():N}.db");
    private readonly FakeItemServer _server = new();
    private readonly List<SyncReport> _reports = [];
    private LocalCache _cache;
    private ItemStore _store;
    private string? _user = "ana";
    private bool _renews;
    private int _renewals;

    public ItemStoreTests()
    {
        _cache = LocalCache.Open(_path);
        _store = NewStore();
    }

    public void Dispose()
    {
        _cache.Dispose();
        foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_path) + "*"))
            File.Delete(file);
    }

    private ItemStore NewStore()
    {
        var session = new SessionRetry(() =>
        {
            _renewals++;
            return Task.FromResult(_renews);
        });
        var store = new ItemStore(_server, _cache, () => _user, session);
        store.Settled += _reports.Add;
        return store;
    }

    private void Restart()
    {
        _cache.Dispose();
        _cache = LocalCache.Open(_path);
        _store = NewStore();
        _store.LoadCached();
    }

    private static ItemData NewItem(string title, string? category = null, string? notes = null) =>
        ItemData.New(new ItemFields(title, $"https://{title}.test", ItemTypes.Url, category, notes));

    private static ItemFields Fields(string title, string? notes = null) =>
        new(title, "https://edited.test", ItemTypes.Url, null, notes);

    private async Task<ItemData> OnServerAsync(string title, string? notes = null)
    {
        var item = NewItem(title, notes: notes) with { IsFavorite = true, UsageCount = 7, LinkStatus = "broken" };
        _server.Rows[item.Id] = item.ToItem("ana");
        await _store.ReloadAsync();
        return item;
    }

    [Fact]
    public async Task TheCopyOnTheDeviceKeepsEverythingOfAnItem()
    {
        var item = await OnServerAsync("a", "my notes");
        Restart();
        Assert.Equal(item, ItemData.Of(Assert.Single(_store.Items)));
    }

    [Fact]
    public async Task AnItemAddedOfflineIsShownAndSentLaterWithItsTags()
    {
        _server.Offline = true;
        var item = NewItem("a");
        Assert.Equal(WriteOutcome.Queued, await _store.ApplyAsync(new InsertChange(item, ["t"])));
        Restart();
        Assert.Equal(item.Id, Assert.Single(_store.Items).Id);

        _server.Offline = false;
        await _store.FlushAsync();
        Assert.Equal("a", _server.Rows[item.Id].Title);
        Assert.Equal(["t"], _server.Tags[item.Id]);
        Assert.Equal(0, _store.PendingCount);
        Assert.Equal(1, Assert.Single(_reports).Sent);
    }

    [Fact]
    public async Task AnEditMadeOfflineNeverOverwritesALaterOne()
    {
        var item = await OnServerAsync("a");
        _server.Offline = true;
        await _store.ApplyAsync(new UpdateChange(item.Id, Fields("first")));
        Assert.Equal("first", Assert.Single(_store.Items).Title);

        _server.Offline = false;
        Assert.Equal(WriteOutcome.Done, await _store.ApplyAsync(new UpdateChange(item.Id, Fields("second"))));
        await _store.FlushAsync();
        Assert.Equal("second", _server.Rows[item.Id].Title);
        Assert.Equal("second", Assert.Single(_store.Items).Title);
    }

    [Fact]
    public async Task ATagThatFailsToSaveLeavesTheItemOnceAndIsSentLater()
    {
        _server.Failures.Enqueue(null);
        _server.Failures.Enqueue(new HttpRequestException("cut"));
        var item = NewItem("a");
        Assert.Equal(WriteOutcome.Queued, await _store.ApplyAsync(new InsertChange(item, ["t"])));
        await _store.FlushAsync();
        Assert.Equal(item.Id, Assert.Single(_server.Rows).Key);
        Assert.Equal(["t"], _server.Tags[item.Id]);
        Assert.Empty(Assert.Single(_reports, r => r.Sent == 1).Renamed);
    }

    [Fact]
    public async Task ATakenTitleIsToldToWhoAsksAndNothingWaits()
    {
        await OnServerAsync("a");
        var refusal = await Assert.ThrowsAnyAsync<Exception>(
            () => _store.ApplyAsync(new InsertChange(NewItem("a"), []))
        );
        Assert.Equal(SyncProblem.DuplicateTitle, SyncErrors.Of(refusal));
        Assert.Equal(0, _store.PendingCount);
        Assert.Single(_store.Items);
    }

    [Fact]
    public async Task ATakenTitleThatWaitedGetsANumber()
    {
        _server.Offline = true;
        var mine = NewItem("a");
        await _store.ApplyAsync(new InsertChange(mine, []));
        _server.Offline = false;
        foreach (var title in new[] { "a", "a (2)" })
        {
            var other = NewItem(title);
            _server.Rows[other.Id] = other.ToItem("ana");
        }
        await _store.FlushAsync();
        Assert.Equal("a (3)", _server.Rows[mine.Id].Title);
        Assert.Equal("a (3)", Assert.Single(_store.Items).Title);
        Assert.Equal(["a (3)"], Assert.Single(_reports).Renamed);
    }

    [Fact]
    public async Task ACategoryThatIsGoneIsLeftOut()
    {
        _server.Offline = true;
        var item = NewItem("a", category: "deleted");
        await _store.ApplyAsync(new InsertChange(item, []));
        _server.Offline = false;
        await _store.FlushAsync();
        Assert.Null(_server.Rows[item.Id].CategoryId);
        Assert.Equal("a", _server.Rows[item.Id].Title);
    }

    [Fact]
    public async Task ARefusedChangeStaysWithoutHoldingTheRest()
    {
        _server.Offline = true;
        var refused = NewItem("refused");
        await _store.ApplyAsync(new InsertChange(refused, []));
        await _store.ApplyAsync(new FavoriteChange(refused.Id, true));
        var fine = NewItem("fine");
        await _store.ApplyAsync(new InsertChange(fine, []));

        _server.Offline = false;
        _server.Failures.Enqueue(ServerAnswer.Of(400, "23514"));
        _server.Failures.Enqueue(ServerAnswer.Of(400, "23514"));
        await _store.FlushAsync();
        Assert.Equal(fine.Id, Assert.Single(_server.Rows).Key);
        Assert.Equal(2, _store.PendingCount);
        Assert.Equal(2, _store.Items.Count);
        Assert.Equal(refused.Id, Assert.Single(Assert.Single(_reports).Refused).Change.ItemId);

        await _store.FlushAsync();
        Assert.True(_server.Rows[refused.Id].IsFavorite);
        Assert.Equal(0, _store.PendingCount);
    }

    private async Task<ItemData> RefusedAsync()
    {
        _server.Offline = true;
        var refused = NewItem("refused");
        await _store.ApplyAsync(new InsertChange(refused, ["urgent"]));
        _server.Offline = false;
        _server.Failures.Enqueue(ServerAnswer.Of(400, "23514"));
        await _store.FlushAsync();
        return refused;
    }

    [Fact]
    public async Task CorrectingARefusedItemIsEnoughForItToGo()
    {
        var refused = await RefusedAsync();
        _server.Failures.Enqueue(ServerAnswer.Of(400, "23514"));
        Assert.Equal(
            WriteOutcome.Done,
            await _store.ApplyAsync(new UpdateChange(refused.Id, Fields("corrected", "notes")))
        );
        var row = _server.Rows[refused.Id];
        Assert.Equal(("corrected", "notes"), (row.Title, row.Description));
        Assert.Equal(["urgent"], _server.Tags[refused.Id]);
        Assert.Equal(0, _store.PendingCount);
        Assert.Equal("corrected", Assert.Single(_store.Items).Title);
    }

    [Fact]
    public async Task AnEditRefusedAfterItsItemWentIsNotTakenForSent()
    {
        _server.Offline = true;
        var item = NewItem("fine");
        await _store.ApplyAsync(new InsertChange(item, []));
        await _store.ApplyAsync(new UpdateChange(item.Id, Fields("too long")));

        _server.Offline = false;
        _server.Failures.Enqueue(null);
        _server.Failures.Enqueue(ServerAnswer.Of(500, "54000"));
        await _store.FlushAsync();
        Assert.Equal("fine", _server.Rows[item.Id].Title);
        Assert.Equal(1, _store.PendingCount);
        Assert.Equal("too long", Assert.Single(_store.Items).Title);
        Assert.Single(Assert.Single(_reports).Refused);
    }

    [Fact]
    public async Task DeletingARefusedItemEmptiesTheQueue()
    {
        var refused = await RefusedAsync();
        _server.Failures.Enqueue(ServerAnswer.Of(400, "23514"));
        Assert.Equal(WriteOutcome.Done, await _store.ApplyAsync(new DeleteChange(refused.Id)));
        Assert.Empty(_server.Rows);
        Assert.Empty(_store.Items);
        Assert.Equal(0, _store.PendingCount);
    }

    [Fact]
    public async Task ACorrectionRefusedTooIsToldAndTheItemStays()
    {
        var refused = await RefusedAsync();
        _server.Failures.Enqueue(ServerAnswer.Of(400, "23514"));
        _server.Failures.Enqueue(ServerAnswer.Of(400, "23514"));
        await Assert.ThrowsAnyAsync<Exception>(() =>
            _store.ApplyAsync(new UpdateChange(refused.Id, Fields("still wrong")))
        );
        Assert.Equal(1, _store.PendingCount);
        Assert.Equal(refused.Id, Assert.Single(_store.Waiting()).ItemId);
    }

    [Fact]
    public async Task ABusyServerKeepsTheQueue()
    {
        _server.Offline = true;
        await _store.ApplyAsync(new InsertChange(NewItem("a"), []));
        Assert.Equal(["a"], _store.Waiting().Select(c => c.Title));
        _server.Offline = false;
        _server.Failures.Enqueue(ServerAnswer.Of(503));
        await _store.FlushAsync();
        Assert.Equal(1, _store.PendingCount);
    }

    [Fact]
    public async Task AnExpiredSessionIsRenewedAndTheChangeGoes()
    {
        _renews = true;
        _server.Failures.Enqueue(ServerAnswer.Of(401));
        Assert.Equal(WriteOutcome.Done, await _store.ApplyAsync(new InsertChange(NewItem("a"), [])));
        Assert.Equal(1, _renewals);
        Assert.Single(_server.Rows);
    }

    [Fact]
    public async Task ASessionThatCannotBeRenewedLeavesTheChangeWaiting()
    {
        _server.Failures.Enqueue(ServerAnswer.Of(401));
        Assert.Equal(WriteOutcome.Queued, await _store.ApplyAsync(new InsertChange(NewItem("a"), [])));
        Assert.Equal(1, _store.PendingCount);
    }

    [Fact]
    public async Task AnItemDeletedElsewhereDropsItsChange()
    {
        var item = await OnServerAsync("a");
        _server.Offline = true;
        await _store.ApplyAsync(new UpdateChange(item.Id, Fields("b")));
        _server.Offline = false;
        _server.Rows.Clear();
        await _store.FlushAsync();
        Assert.Equal(1, Assert.Single(_reports).Gone);
        Assert.Equal(0, _store.PendingCount);
    }

    [Fact]
    public async Task ADeletedItemComesBackWholeWhenUndoneEvenOffline()
    {
        var item = await OnServerAsync("a", "my notes");
        _server.Offline = true;
        await _store.ApplyAsync(new DeleteChange(item.Id));
        Assert.Empty(_store.Items);
        await _store.ApplyAsync(new InsertChange(item, ["t"], Restores: true));
        Assert.Equal(item, ItemData.Of(Assert.Single(_store.Items)));
        _server.Offline = false;
        await _store.FlushAsync();
        Assert.Equal(item, ItemData.Of(_server.Rows[item.Id]));
        Assert.Equal(["t"], _server.Tags[item.Id]);
    }

    [Fact]
    public async Task AnArchivedItemComesBackWhenUndoneOffline()
    {
        var item = await OnServerAsync("a");
        _server.Offline = true;
        await _store.ApplyAsync(new ArchiveChange(item.Id, true));
        Assert.Empty(_store.Items);
        await _store.ApplyAsync(new ArchiveChange(item.Id, false, item));
        Assert.Equal(item, ItemData.Of(Assert.Single(_store.Items)));
    }

    [Fact]
    public async Task AReadThatWasUnderWayDoesNotUndoAChange()
    {
        var item = await OnServerAsync("a");
        _server.DuringList = () => _store.ApplyAsync(new DeleteChange(item.Id));
        await _store.ReloadAsync();
        Assert.Empty(_store.Items);
    }

    [Fact]
    public async Task AReadShowsTheChangesThatWaitOnTop()
    {
        var item = await OnServerAsync("a");
        _server.Offline = true;
        await _store.ApplyAsync(new UpdateChange(item.Id, Fields("b")));
        _server.Offline = false;
        await _store.ReloadAsync();
        Assert.Equal("b", Assert.Single(_store.Items).Title);
    }

    [Fact]
    public async Task EachUserHasTheirOwnListAndQueue()
    {
        _server.Offline = true;
        await _store.ApplyAsync(new InsertChange(NewItem("a"), []));
        _user = "luis";
        _store.Clear();
        _store.LoadCached();
        Assert.Empty(_store.Items);
        Assert.Equal(0, _store.PendingCount);
        _server.Offline = false;
        await _store.FlushAsync();
        Assert.Empty(_server.Rows);
        _user = "ana";
        Assert.Equal(1, _store.PendingCount);
    }

    [Fact]
    public async Task AnAnswerThatComesAfterTheUserLeftIsNotShownToTheNext()
    {
        _server.DuringInsert = () =>
        {
            _user = null;
            _store.Clear();
        };
        await _store.ApplyAsync(new InsertChange(NewItem("of ana"), []));
        _user = "luis";
        _store.LoadCached();
        Assert.Empty(_store.Items);
    }

    [Fact]
    public async Task AnImportSettlesWhatTheServerRefuses()
    {
        await OnServerAsync("a");
        var report = await _store.SettleAsync(
            [new InsertChange(NewItem("a"), []), new InsertChange(NewItem("b"), [])]
        );
        Assert.Equal(2, report.Sent);
        Assert.Equal(["a (2)"], report.Renamed);
        Assert.Empty(_reports);
    }

    [Fact]
    public void ARefusedChangeLeavesNoTraceThoughTheListIsReadMeanwhile() =>
        OneThread.Run(async () =>
        {
            var item = await OnServerAsync("a");
            await OnServerAsync("taken");
            ItemChange[] refused = [new InsertChange(NewItem("taken"), []), new UpdateChange(item.Id, Fields("taken"))];
            foreach (var change in refused)
            {
                _server.DuringWrite = () => _store.ReloadAsync();
                await Assert.ThrowsAnyAsync<Exception>(() => _store.ApplyAsync(change));
                Assert.Equal(["a", "taken"], _store.Items.Select(i => i.Title).Order());
                Assert.Equal(["a", "taken"], _cache.LoadItems("ana").Select(i => i.Title).Order());
            }
        });

    [Fact]
    public void ARefusalIsToldToWhoeverAskedThoughOthersAreSending() =>
        OneThread.Run(async () =>
        {
            await OnServerAsync("taken");
            var busy = new TaskCompletionSource();
            _server.DuringWrite = () => busy.Task;
            var import = _store.SettleAsync([new InsertChange(NewItem("b"), []), new InsertChange(NewItem("c"), [])]);
            var flush = _store.FlushAsync();
            var added = _store.ApplyAsync(new InsertChange(NewItem("taken"), []));
            var flushAfter = _store.FlushAsync();
            busy.SetResult();
            await Assert.ThrowsAnyAsync<Exception>(() => added);
            await Task.WhenAll(import, flush, flushAfter);
            Assert.Equal(["b", "c", "taken"], _server.Rows.Values.Select(i => i.Title).Order());
            Assert.Equal(0, _store.PendingCount);
        });

    [Fact]
    public void AChangeDoesNotWaitForTheWholeImport() =>
        OneThread.Run(async () =>
        {
            var item = await OnServerAsync("a");
            var first = new TaskCompletionSource();
            var second = new TaskCompletionSource();
            _server.DuringWrite = async () =>
            {
                await first.Task;
                _server.DuringWrite = () => second.Task;
            };
            var import = _store.SettleAsync(
                [.. new[] { "b", "c", "d" }.Select(title => new InsertChange(NewItem(title), []))]
            );
            var deleted = _store.ApplyAsync(new DeleteChange(item.Id));
            first.SetResult();
            Assert.Equal(WriteOutcome.Done, await deleted.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(import.IsCompleted);
            second.SetResult();
            await import;
            Assert.Equal(["b", "c", "d"], _store.Items.Select(i => i.Title).Order());
        });

    [Fact]
    public void WhatIsUndoneDoesNotWaitForTheWholeImportEither() =>
        OneThread.Run(async () =>
        {
            var first = new TaskCompletionSource();
            var second = new TaskCompletionSource();
            _server.DuringWrite = async () =>
            {
                await first.Task;
                _server.DuringWrite = async () => _server.DuringWrite = () => second.Task;
            };
            var import = _store.SettleAsync(
                [.. new[] { "b", "c", "d" }.Select(title => new InsertChange(NewItem(title), []))]
            );
            var undone = _store.SettleAsync([new InsertChange(NewItem("back"), [], Restores: true)]);
            first.SetResult();
            await undone.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(import.IsCompleted);
            Assert.Contains(_server.Rows.Values, i => i.Title == "back");
            second.SetResult();
            await import;
        });

    [Fact]
    public async Task TheServerDatesANewItemAndOneThatComesBackKeepsItsDate()
    {
        var added = NewItem("a");
        var deleted = NewItem("b") with { CreatedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        await _store.ApplyAsync(new InsertChange(added, []));
        await _store.ApplyAsync(new InsertChange(deleted, [], Restores: true));
        Assert.Null(_server.Rows[added.Id].CreatedAt);
        Assert.Equal(deleted.CreatedAt, _server.Rows[deleted.Id].CreatedAt);
    }

    [Fact]
    public async Task OneOfSeveralThatIsGoneDoesNotStopTheRest()
    {
        var items = new[] { await OnServerAsync("a"), await OnServerAsync("b"), await OnServerAsync("c") };
        _server.Rows.Remove(items[1].Id);
        Assert.Equal(WriteOutcome.SomeGone, await _store.ApplyAsync([.. items.Select(i => new ArchiveChange(i.Id, true))]));
        Assert.Empty(_store.Items);
        Assert.All(_server.Rows.Values, i => Assert.NotNull(i.ArchivedAt));
        Assert.Empty(_reports);
        await Assert.ThrowsAsync<ItemGoneException>(() => _store.ApplyAsync(new FavoriteChange(items[1].Id, true)));
    }

    [Fact]
    public async Task ItTellsWhenChangesHaveToWait()
    {
        var delays = 0;
        _store.Delayed += () => delays++;
        await _store.ApplyAsync(new InsertChange(NewItem("a"), []));
        Assert.Equal(0, delays);
        _server.Offline = true;
        await _store.ApplyAsync(new InsertChange(NewItem("b"), []));
        Assert.Equal(1, delays);
    }

    [Fact]
    public void AnOlderReadDoesNotReplaceALaterOne() =>
        OneThread.Run(async () =>
        {
            var item = await OnServerAsync("a");
            _server.DuringList = () =>
            {
                _server.Rows.Remove(item.Id);
                return _store.ReloadAsync();
            };
            await _store.ReloadAsync();
            Assert.Empty(_store.Items);
        });

    /// <summary>The client leaves out of what it sends the columns marked so, which would then change when a deleted item comes back.</summary>
    [Fact]
    public void WhatIsKnownOfADeletedItemIsSentWhenItComesBack()
    {
        var restored = typeof(ItemData).GetProperties().Select(p => p.Name).Except([nameof(ItemData.Id), nameof(ItemData.UpdatedAt)]);
        foreach (var name in restored)
        {
            var column = typeof(Item).GetProperty(name)!.GetCustomAttribute<ColumnAttribute>()!;
            Assert.False(column.IgnoreOnInsert || column.IgnoreOnUpdate, name);
        }
    }

    [Fact]
    public async Task DeletedItemsComeBackThoughTheirTitleOrCategoryIsNoLongerFree()
    {
        await OnServerAsync("a");
        var items = new[] { NewItem("a"), NewItem("b", category: "deleted"), NewItem("c") };
        var report = await _store.SettleAsync([.. items.Select(item => new InsertChange(item, []))]);
        Assert.Equal(["a (2)"], report.Renamed);
        Assert.Equal(["a", "a (2)", "b", "c"], _store.Items.Select(i => i.Title).Order());
        Assert.Null(_server.Rows[items[1].Id].CategoryId);
        Assert.Equal(0, _store.PendingCount);
    }

    [Fact]
    public async Task AChangeTheDiskCannotForgetIsNeitherRefusedNorSentAgain()
    {
        var item = await OnServerAsync("a");
        using (var other = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            other.Open();
            using var command = other.CreateCommand();
            command.CommandText = "CREATE TRIGGER keep BEFORE DELETE ON pending_ops BEGIN SELECT RAISE(FAIL, 'full'); END";
            command.ExecuteNonQuery();
        }
        Assert.Equal(WriteOutcome.Done, await _store.ApplyAsync(new UpdateChange(item.Id, Fields("b"))));
        Assert.Equal(0, _store.PendingCount);
        _server.Rows[item.Id].Title = "changed elsewhere";
        await _store.FlushAsync();
        await _store.ReloadAsync();
        Assert.Equal("changed elsewhere", Assert.Single(_store.Items).Title);
        Assert.Empty(_reports);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatComesBetweenARefusedChangeAndItsCorrectionDoesNotBlockIt(bool deleted)
    {
        var item = await OnServerAsync("a");
        _server.Offline = true;
        await _store.ApplyAsync(new UpdateChange(item.Id, Fields("refused")));
        await _store.ApplyAsync(new FavoriteChange(item.Id, true));
        await _store.ApplyAsync(deleted ? new DeleteChange(item.Id) : new UpdateChange(item.Id, Fields("good")));
        _server.Offline = false;
        _server.Failures.Enqueue(ServerAnswer.Of(500, "54000"));
        await _store.FlushAsync();
        Assert.Equal(0, _store.PendingCount);
        if (deleted)
            Assert.Empty(_server.Rows);
        else
            Assert.Equal(("good", true), (_server.Rows[item.Id].Title, _server.Rows[item.Id].IsFavorite));
    }

    [Fact]
    public async Task TheQueueOfEarlierVersionsIsSentOnce()
    {
        _cache.Dispose();
        using (var old = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            old.Open();
            using var cmd = old.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE items_cache (id TEXT PRIMARY KEY);
                INSERT INTO pending_ops (user_id, op, payload) VALUES
                    ('ana', 'add', '{"Title":"old","Value":"https://old.test","Type":"url","CategoryId":null,"TagIds":["t"],"Description":"notes"}'),
                    ('ana', 'unknown', '{}');
                """;
            cmd.ExecuteNonQuery();
        }
        _cache = LocalCache.Open(_path);
        _store = NewStore();
        var id = Assert.Single(_cache.ReadPending("ana")).Change.ItemId;
        Assert.Equal(id, Assert.Single(_cache.ReadPending("ana")).Change.ItemId);

        await _store.FlushAsync();
        Assert.Equal("notes", _server.Rows[id].Description);
        Assert.Equal(["t"], _server.Tags[id]);
    }

    private string[] SetAside => Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_path) + ".unreadable-*");

    [Fact]
    public void AFileThatIsNoDatabaseIsSetAside()
    {
        _cache.Dispose();
        File.WriteAllText(_path, new string('x', 8192));
        _cache = LocalCache.Open(_path);
        Assert.Empty(_cache.ReadPending("ana"));
        Assert.True(_cache.ReplacesDamaged);
        Assert.Single(SetAside);
    }

    [Fact]
    public async Task ADamagedDatabaseIsSetAside()
    {
        _server.Offline = true;
        for (var i = 0; i < 40; i++)
            await _store.ApplyAsync(new InsertChange(NewItem($"item {i}", notes: new string('n', 500)), []));
        _cache.Dispose();
        using (var file = File.OpenWrite(_path))
        {
            file.Position = 4096 * 3;
            file.Write(Enumerable.Repeat((byte)0xEE, 4096 * 2).ToArray());
        }
        _cache = LocalCache.Open(_path);
        Assert.Empty(_cache.ReadPending("ana"));
        Assert.Single(SetAside);
    }

    [Fact]
    public async Task AFileThatCannotBeWrittenKeepsItsQueue()
    {
        _server.Offline = true;
        await _store.ApplyAsync(new InsertChange(NewItem("a"), []));
        _cache.Dispose();
        using (var connection = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE pending_ops DROP COLUMN user_id";
            command.ExecuteNonQuery();
        }
        File.SetAttributes(_path, FileAttributes.ReadOnly);
        Assert.Throws<SqliteException>(() => LocalCache.Open(_path));
        File.SetAttributes(_path, FileAttributes.Normal);
        Assert.Empty(SetAside);

        _cache = LocalCache.Open(_path);
        Assert.Single(_cache.ReadPending(""));
    }
}
