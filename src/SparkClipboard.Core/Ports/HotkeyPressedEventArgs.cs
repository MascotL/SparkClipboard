namespace SparkClipboard.Core.Ports;

public sealed class HotkeyPressedEventArgs(string name, HotkeyGesture gesture) : EventArgs
{
    public string Name { get; } = name;

    public HotkeyGesture Gesture { get; } = gesture;
}
