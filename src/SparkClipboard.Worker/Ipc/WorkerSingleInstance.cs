using System.Security.Cryptography;
using System.Text;

namespace SparkClipboard.Worker.Ipc;

/// <summary>One Worker per interactive Windows session and pipe name.</summary>
internal sealed class WorkerSingleInstance : IDisposable
{
    private readonly Mutex _mutex;

    private WorkerSingleInstance(Mutex mutex) => _mutex = mutex;

    public static WorkerSingleInstance? TryAcquire(string pipeName)
    {
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pipeName))).ToLowerInvariant()[..16];
        var mutex = new Mutex(initiallyOwned: true, name: $"Local\\SparkClipboard.Worker.{digest}", out var createdNew);
        if (createdNew) return new WorkerSingleInstance(mutex);
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        try { _mutex.ReleaseMutex(); }
        catch (ApplicationException) { }
        _mutex.Dispose();
    }
}
