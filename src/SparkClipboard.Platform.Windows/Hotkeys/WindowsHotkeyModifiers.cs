using SparkClipboard.Core.Ports;

namespace SparkClipboard.Platform.Windows.Hotkeys;

public static class WindowsHotkeyModifiers
{
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    public static uint ToWin32(HotkeyModifiers modifiers, bool noRepeat = true)
    {
        uint value = noRepeat ? ModNoRepeat : 0;

        if (modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            value |= ModAlt;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Control))
        {
            value |= ModControl;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            value |= ModShift;
        }

        if (modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            value |= ModWin;
        }

        return value;
    }
}
