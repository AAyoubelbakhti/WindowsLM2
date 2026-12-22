namespace LinkManager2.Data;

/// <summary>Runs a request again, once, with a renewed session when the server no longer took the one it had.</summary>
public sealed class SessionRetry(Func<Task<bool>> renewSession)
{
    public async Task<T> RunAsync<T>(Func<Task<T>> request)
    {
        try
        {
            return await request();
        }
        catch (Exception ex) when (SyncErrors.Of(ex) == SyncProblem.SessionExpired)
        {
            if (!await renewSession())
                throw;
        }
        return await request();
    }

    public Task RunAsync(Func<Task> request) =>
        RunAsync(async () =>
        {
            await request();
            return true;
        });
}
