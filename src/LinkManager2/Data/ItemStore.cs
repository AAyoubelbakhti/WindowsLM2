using Microsoft.Data.Sqlite;

namespace LinkManager2.Data;

/// <summary>Whether changes reached the server or wait on this device.</summary>
public enum WriteOutcome
{
    Done,
    Queued,

    /// <summary>All reached the server but those to items that no longer exist.</summary>
    SomeGone,
}

/// <summary>What sending the queue did, for the app to tell.</summary>
public sealed class SyncReport
{
    public int Sent { get; set; }

    /// <summary>The titles given to the items whose own was taken.</summary>
    public List<string> Renamed { get; } = [];

    /// <summary>How many changes that were waiting were to items that no longer exist.</summary>
    public int Gone { get; set; }

    /// <summary>Whether an item among several that were asked to change no longer exists.</summary>
    public bool IsAskedGone { get; set; }

    /// <summary>The changes the server refuses, which stay in the queue.</summary>
    public List<PendingChange> Refused { get; } = [];

    public bool IsEmpty => Sent == 0 && Gone == 0 && Refused.Count == 0;
}

/// <summary>
/// The items of the signed-in user as the app shows them: those of the server with the changes not sent yet on top. A
/// change goes to the queue on disk before it goes to the server, and changes go in the order they were made, so none
/// is lost or overtaken whether the connection, the session or the app fails. It is used from the UI thread alone.
/// </summary>
public sealed class ItemStore(
    IItemServer server,
    LocalCache cache,
    Func<string?> currentUser,
    SessionRetry session
)
{
    /// <summary>How many titles are tried for an item whose own is taken before leaving it in the queue.</summary>
    private const int MaxTitles = 100;

    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly HashSet<long> _made = [];

    /// <summary>The items as the server has them, for all this device knows.</summary>
    private List<Item> _saved = [];

    /// <summary>Those with the changes that wait on top, which are the ones shown.</summary>
    private List<Item> _items = [];

    /// <summary>The changes whose makers wait to be told how they go, which no other sending may settle for them.</summary>
    private readonly HashSet<long> _awaited = [];

    /// <summary>For each reading under way, the changes that have reached the server since it began.</summary>
    private readonly List<List<ItemChange>> _readings = [];
    private int _reads;
    private int _lastShown;
    private int _senders;

    /// <summary>Raised once changes that were waiting were sent, dropped or refused, with what became of them.</summary>
    public event Action<SyncReport>? Settled;

    /// <summary>Raised when changes have to wait because the server cannot be asked for now.</summary>
    public event Action? Delayed;

    public IReadOnlyList<Item> Items => _items;

    public int PendingCount => currentUser() is { } user ? Pending(user).Count : 0;

    /// <summary>The changes not sent yet, in order.</summary>
    public IReadOnlyList<ItemChange> Waiting() =>
        currentUser() is { } user ? [.. Pending(user).Select(p => p.Change)] : [];

    /// <summary>Shows the copy on this device, unless there is a list already.</summary>
    public void LoadCached()
    {
        if (_items.Count > 0 || currentUser() is not { } user)
            return;
        _saved = cache.LoadItems(user);
        _items = WithPending(user);
    }

    /// <summary>Reads the items from the server, unless a later reading has been shown by the time the answer comes.</summary>
    public async Task ReloadAsync()
    {
        var user = RequireUser();
        var read = ++_reads;
        var (answer, sent) = await ReadAsync(() => session.RunAsync(() => server.ListAsync()));
        if (read < _lastShown)
            return;
        _lastShown = read;
        List<Item> items = [.. answer];
        foreach (var change in sent)
            change.ApplyTo(items, user);
        Show(user, items);
    }

    /// <summary>Reads something from the server and gives with it the changes that got there meanwhile, which the answer may not have.</summary>
    public async Task<(T Answer, IReadOnlyList<ItemChange> Sent)> ReadAsync<T>(Func<Task<T>> read)
    {
        var sent = new List<ItemChange>();
        _readings.Add(sent);
        try
        {
            return (await read(), sent);
        }
        finally
        {
            _readings.Remove(sent);
        }
    }

    /// <summary>
    /// Makes <paramref name="changes"/>, after any that were waiting. One the server refuses is not kept, as whoever
    /// asked is there to correct it: the refusal is thrown, with the changes before it done. When they are several, one to
    /// an item that is gone does not stop the rest.
    /// </summary>
    public async Task<WriteOutcome> ApplyAsync(params IReadOnlyList<ItemChange> changes)
    {
        var user = RequireUser();
        var own = cache.Enqueue(user, changes).Select(c => c.Id).ToHashSet();
        var report = new SyncReport();
        _awaited.UnionWith(own);
        try
        {
            await SendAsync(user, own, own, report);
            if (own.Any(IsPending))
                return WriteOutcome.Queued;
            return report.IsAskedGone ? WriteOutcome.SomeGone : WriteOutcome.Done;
        }
        finally
        {
            _awaited.ExceptWith(own);
            Show(user, _saved);
            Tell(report);
        }
    }

    /// <summary>Makes <paramref name="changes"/> that no one is there to correct, as those that were waiting: what the server refuses is settled or stays in the queue instead of being thrown.</summary>
    public Task<SyncReport> SettleAsync(IReadOnlyList<ItemChange> changes)
    {
        var asked = cache.Enqueue(RequireUser(), changes).Select(c => c.Id).ToHashSet();
        return SendWaitingAsync(asked);
    }

    /// <summary>Sends what was waiting. The changes a refusal would lose are settled instead: a taken title gets a number, and a category that is gone is left out.</summary>
    public async Task FlushAsync() => Tell(await SendWaitingAsync([]));

    private async Task<SyncReport> SendWaitingAsync(HashSet<long> asked)
    {
        var report = new SyncReport();
        if (currentUser() is not { } user || Pending(user).Count == 0)
            return report;
        await SendAsync(user, [], asked, report);
        Show(user, _saved);
        return report;
    }

    /// <summary>Forgets the lists in memory, as when the account changes.</summary>
    public void Clear()
    {
        _saved = [];
        _items = [];
    }

    /// <summary>
    /// Sends the user's queue in order, taking each change off it once it is done, until one cannot go for now. Those
    /// numbered in <paramref name="own"/> throw when refused; the rest are settled, as <paramref name="report"/> tells. While
    /// others are sending they take turns, a change each, and those who <paramref name="asked"/> for some send only what
    /// their items need, so that no one waits for a long import.
    /// </summary>
    private async Task SendAsync(string user, HashSet<long> own, HashSet<long> asked, SyncReport report)
    {
        var queue = Pending(user);
        if (_senders > 0 && asked.Count > 0)
        {
            var items = queue.Where(p => asked.Contains(p.Id)).Select(p => p.Change.ItemId).ToHashSet();
            queue = [.. queue.Where(p => items.Contains(p.Change.ItemId))];
        }
        var closedItems = new HashSet<string>();
        _senders++;
        try
        {
            foreach (var pending in queue)
            {
                if (closedItems.Contains(pending.Change.ItemId))
                    continue;
                await _sending.WaitAsync();
                try
                {
                    if (currentUser() != user)
                        return;
                    if (!IsPending(pending.Id))
                        continue;
                    var problem = IsAwaitedByOthers(pending.Id, own)
                        ? SyncProblem.Rejected
                        : await SendNextAsync(pending, queue, user, own, report);
                    if (problem is SyncProblem.Offline or SyncProblem.SessionExpired)
                    {
                        Delayed?.Invoke();
                        return;
                    }
                    if (IsRefusal(problem))
                        closedItems.Add(pending.Change.ItemId);
                }
                finally
                {
                    _sending.Release();
                }
            }
        }
        finally
        {
            _senders--;
        }
    }

    private bool IsAwaitedByOthers(long id, HashSet<long> own) => _awaited.Contains(id) && !own.Contains(id);

    /// <summary>Sends the change <paramref name="next"/> of the <paramref name="queue"/>, with the later ones that correct it if the server refuses it alone. Returns what went wrong, or null.</summary>
    private async Task<SyncProblem?> SendNextAsync(
        PendingChange next,
        IReadOnlyList<PendingChange> queue,
        string user,
        HashSet<long> own,
        SyncReport report
    )
    {
        var problem = await TrySendAsync([next], next.Change, user, own, report);
        if (IsRefusal(problem))
        {
            var ofItem = queue.Where(p =>
                p.Id >= next.Id && p.Change.ItemId == next.Change.ItemId && !IsAwaitedByOthers(p.Id, own)
            );
            if (Corrected([.. ofItem]) is { } whole)
                problem = await TrySendAsync(whole.Parts, whole.Change, user, own, report);
        }
        if (problem == SyncProblem.ItemGone)
        {
            Forget(next.Id);
            _saved.RemoveAll(i => i.Id == next.Change.ItemId);
            if (own.Contains(next.Id))
                report.IsAskedGone = true;
            else
                report.Gone++;
        }
        else if (IsRefusal(problem))
        {
            report.Refused.Add(next);
        }
        return problem;
    }

    private static bool IsRefusal(SyncProblem? problem) =>
        problem is not (null or SyncProblem.Offline or SyncProblem.SessionExpired or SyncProblem.ItemGone);

    /// <summary>
    /// The first of the changes that wait for one item, which the server refused, with what the later ones correct of it, as a
    /// single change and the parts it is made of; null when they correct nothing. A delete leaves nothing else to do; the
    /// changes that have nothing to do with the refused one go after it.
    /// </summary>
    private static (IReadOnlyList<PendingChange> Parts, ItemChange Change)? Corrected(IReadOnlyList<PendingChange> waiting)
    {
        var parts = new List<PendingChange> { waiting[0] };
        var whole = waiting[0].Change;
        for (var i = 1; i < waiting.Count; i++)
        {
            if (waiting[i].Change is DeleteChange delete)
                return ([.. waiting.Take(i + 1)], delete);
            if (whole.Then(waiting[i].Change) is not { } corrected)
                continue;
            whole = corrected;
            parts.Add(waiting[i]);
        }
        return parts.Count > 1 ? (parts, whole) : null;
    }

    /// <summary>Sends <paramref name="change"/>, which does what <paramref name="parts"/> of the queue do, and takes them off it. Returns what went wrong, or null.</summary>
    private async Task<SyncProblem?> TrySendAsync(
        IReadOnlyList<PendingChange> parts,
        ItemChange change,
        string user,
        HashSet<long> own,
        SyncReport report
    )
    {
        var isOwn = parts.Any(p => own.Contains(p.Id));
        ItemChange sent;
        try
        {
            sent = isOwn ? await SendOneAsync(change, user) : await SendSettledAsync(change, user);
        }
        catch (Exception ex)
        {
            var problem = SyncErrors.Of(ex);
            var isOneOfSeveral = own.Count > 1 && problem == SyncProblem.ItemGone;
            if (isOwn && !isOneOfSeveral && problem is not (SyncProblem.Offline or SyncProblem.SessionExpired))
            {
                foreach (var id in own)
                    Forget(id);
                throw;
            }
            Diagnostics.Log($"pending change {parts[0].Id}: {problem}", ex);
            return problem;
        }
        foreach (var part in parts)
            Forget(part.Id);
        if (currentUser() == user)
            sent.ApplyTo(_saved, user);
        foreach (var reading in _readings)
            reading.Add(sent);
        report.Sent += parts.Count(p => !own.Contains(p.Id));
        if (sent.Title is { } title && title != change.Title)
            report.Renamed.Add(title);
        return null;
    }

    /// <summary>Takes a change that was made off the queue. If the disk does not let it, it is not sent again at least while the app runs.</summary>
    private void Forget(long id)
    {
        try
        {
            cache.DeletePending(id);
        }
        catch (SqliteException ex)
        {
            Diagnostics.Log($"forget change {id}", ex);
            _made.Add(id);
        }
    }

    private bool IsPending(long id) => !_made.Contains(id) && cache.IsPending(id);

    /// <summary>The user's changes not made yet, in order.</summary>
    private IReadOnlyList<PendingChange> Pending(string user) =>
        [.. cache.ReadPending(user).Where(p => !_made.Contains(p.Id))];

    private async Task<ItemChange> SendOneAsync(ItemChange change, string user)
    {
        await session.RunAsync(() => change.SendAsync(server, user));
        return change;
    }

    /// <summary>Sends <paramref name="change"/>, with another title while its own is taken and without its category if it is gone, and returns it as it went.</summary>
    private async Task<ItemChange> SendSettledAsync(ItemChange change, string user)
    {
        var title = 1;
        while (true)
        {
            try
            {
                return await SendOneAsync(title == 1 ? change : change.Retitled(title), user);
            }
            catch (Exception ex)
            {
                var problem = SyncErrors.Of(ex);
                if (problem == SyncProblem.DuplicateTitle && change.Title is not null && title < MaxTitles)
                    title++;
                else if (problem == SyncProblem.MissingReference && change.WithoutCategory() is { } uncategorized)
                    change = uncategorized;
                else
                    throw;
            }
        }
    }

    private List<Item> WithPending(string user)
    {
        var items = _saved.ToList();
        foreach (var pending in Pending(user))
            pending.Change.ApplyTo(items, user);
        return items;
    }

    /// <summary>Shows the items <paramref name="saved"/> on the server with the changes that wait, unless the user has left.</summary>
    private void Show(string user, List<Item> saved)
    {
        if (currentUser() != user)
            return;
        _saved = saved;
        _items = WithPending(user);
        cache.SaveItems(user, saved);
    }

    private void Tell(SyncReport report)
    {
        if (!report.IsEmpty)
            Settled?.Invoke(report);
    }

    private string RequireUser() => currentUser() ?? throw new NoSessionException();
}
