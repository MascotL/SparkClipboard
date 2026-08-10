using System.Collections.Concurrent;

namespace SparkClipboard.Platform.Windows.Threading;

public sealed class StaThreadRunner : IDisposable
{
    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private bool _disposed;

    public StaThreadRunner(string name = "SparkClipboard STA")
    {
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = name
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return InvokeAsync<object?>(() =>
        {
            action();
            return null;
        }, cancellationToken);
    }

    public Task<T> InvokeAsync<T>(Func<T> action, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(action);

        var taskSource = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = cancellationToken.Register(() => taskSource.TrySetCanceled(cancellationToken));
        taskSource.Task.ContinueWith(
            _ => registration.Dispose(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        _queue.Add(() =>
        {
            if (taskSource.Task.IsCanceled)
            {
                return;
            }

            try
            {
                taskSource.TrySetResult(action());
            }
            catch (Exception ex)
            {
                taskSource.TrySetException(ex);
            }
        }, cancellationToken);

        return taskSource.Task;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.CompleteAdding();
    }

    private void Run()
    {
        _ready.Set();
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            action();
        }
    }
}
