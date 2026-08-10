namespace SparkClipboard.Core.Ports;

public interface IHotkeyService : IDisposable
{
    event EventHandler<HotkeyPressedEventArgs>? HotkeyPressed;

    void Register(string name, HotkeyGesture gesture);

    bool Unregister(string name);

    void UnregisterAll();
}
