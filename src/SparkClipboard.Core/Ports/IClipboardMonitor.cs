namespace SparkClipboard.Core.Ports;

public interface IClipboardMonitor : IDisposable
{
    event EventHandler? ClipboardChanged;

    bool IsRunning { get; }

    void Start();

    void Stop();
}
