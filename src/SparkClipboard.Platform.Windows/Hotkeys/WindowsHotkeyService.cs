using SparkClipboard.Core.Ports;
using SparkClipboard.Platform.Windows.Native;

namespace SparkClipboard.Platform.Windows.Hotkeys;

public sealed class WindowsHotkeyService : IHotkeyService
{
    private readonly NativeMessageWindow _window;
    private readonly Dictionary<string, RegisteredHotkey> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, RegisteredHotkey> _byId = [];
    private int _nextId = 1000;
    private bool _disposed;

    public WindowsHotkeyService(NativeMessageWindow window)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _window.MessageReceived += OnMessageReceived;
    }

    public event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    public void Register(string name, HotkeyGesture gesture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Hotkey name is required.", nameof(name));
        }

        if (_byName.ContainsKey(name))
        {
            throw new InvalidOperationException($"Hotkey '{name}' is already registered.");
        }

        var id = _nextId++;
        var modifiers = WindowsHotkeyModifiers.ToWin32(gesture.Modifiers);
        if (!NativeMethods.RegisterHotKey(_window.Handle, id, modifiers, (uint)gesture.VirtualKey))
        {
            throw Win32ExceptionFactory.Create($"RegisterHotKey failed for '{name}'.");
        }

        var registration = new RegisteredHotkey(id, name, gesture);
        _byName[name] = registration;
        _byId[id] = registration;
    }

    public bool Unregister(string name)
    {
        if (!_byName.Remove(name, out var registration))
        {
            return false;
        }

        _byId.Remove(registration.Id);
        NativeMethods.UnregisterHotKey(_window.Handle, registration.Id);
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var registration in _byName.Values.ToArray())
        {
            NativeMethods.UnregisterHotKey(_window.Handle, registration.Id);
        }

        _byName.Clear();
        _byId.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        UnregisterAll();
        _window.MessageReceived -= OnMessageReceived;
        _disposed = true;
    }

    private void OnMessageReceived(object? sender, NativeWindowMessageEventArgs eventArgs)
    {
        if (eventArgs.Message == NativeMethods.WmHotkey && _byId.TryGetValue(eventArgs.WParam.ToInt32(), out var registration))
        {
            HotkeyPressed?.Invoke(this, new HotkeyPressedEventArgs(registration.Name, registration.Gesture));
        }
    }

    private sealed record RegisteredHotkey(int Id, string Name, HotkeyGesture Gesture);
}
