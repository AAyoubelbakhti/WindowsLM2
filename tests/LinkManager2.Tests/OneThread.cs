using System.Collections.Concurrent;

namespace LinkManager2.Tests;

/// <summary>Runs asynchronous work on one thread, as the interface of the app does, for what is only used from there.</summary>
internal sealed class OneThread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _posted = [];

    public static void Run(Func<Task> work)
    {
        var before = Current;
        var thread = new OneThread();
        SetSynchronizationContext(thread);
        try
        {
            var running = work();
            running.ContinueWith(_ => thread._posted.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in thread._posted.GetConsumingEnumerable())
                callback(state);
            running.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(before);
        }
    }

    public override void Post(SendOrPostCallback d, object? state) => _posted.Add((d, state));
}
