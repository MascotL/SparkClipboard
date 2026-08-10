using SparkClipboard.Core.Ports;
using SparkClipboard.Platform.Windows.Native;

namespace SparkClipboard.Platform.Windows.Clipboard;

public sealed class WindowsClipboardMonitor : IClipboardMonitor
{
    private readonly NativeMessageWindow _window;
    private bool _disposed;

    public WindowsClipboardMonitor(NativeMessageWindow window)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _window.MessageReceived += OnMessageReceived;
    }

    public event EventHandler? ClipboardChanged;

    public bool IsRunning { get; private set; }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRunning)
        {
            return;
        }

        if (!NativeMethods.AddClipboardFormatListener(_window.Handle))
        {
            throw Win32ExceptionFactory.Create("AddClipboardFormatListener failed.");
        }

        IsRunning = true;
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        NativeMethods.RemoveClipboardFormatListener(_window.Handle);
        IsRunning = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _window.MessageReceived -= OnMessageReceived;
        _disposed = true;
    }

    private void OnMessageReceived(object? sender, NativeWindowMessageEventArgs eventArgs)
    {
        if (eventArgs.Message == NativeMethods.WmClipboardUpdate)
        {
            ClipboardChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
