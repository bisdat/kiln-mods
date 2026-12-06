namespace Bisdat.SurvivorWarehouse;

// The client gate serializes Start, Retire and Take. Task completion never owns mod state.
internal sealed class PendingScreen<T> : IDisposable
{
    private readonly CancellationTokenSource source = new();
    private readonly Task<T> task;

    public PendingScreen(Func<CancellationToken, Task<T>> start)
    {
        try { task = start(source.Token); }
        catch { source.Dispose(); throw; }
    }

    public bool Completed => task.IsCompleted;
    public T Result() => task.GetAwaiter().GetResult();

    // Cancellation can race a successful initial open. Release its handle even if this run retired first.
    public void Retire(Action<T> release)
    {
        _ = task.ContinueWith(t => release(t.Result), CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        Dispose();
    }

    public void Dispose()
    {
        try
        {
            if (!task.IsCompleted) source.Cancel();
            // Even a retired request can fault after cancellation loses to a native result.
            _ = task.ContinueWith(static t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        finally { source.Dispose(); }
    }
}
