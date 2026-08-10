using System.Runtime.InteropServices;
using SparkClipboard.Core.Ports;
using SparkClipboard.Platform.Windows.Native;

namespace SparkClipboard.Platform.Windows.Paste;

public sealed class WindowsPasteExecutor : IPasteExecutor
{
    public Task PasteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var inputs = new[]
        {
            KeyDown(NativeMethods.VkControl),
            KeyDown(NativeMethods.VkV),
            KeyUp(NativeMethods.VkV),
            KeyUp(NativeMethods.VkControl)
        };

        var sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent != inputs.Length)
        {
            TryReleasePasteKeys();
            throw Win32ExceptionFactory.Create("SendInput failed.");
        }

        return Task.CompletedTask;
    }

    private static void TryReleasePasteKeys()
    {
        var inputs = new[]
        {
            KeyUp(NativeMethods.VkV),
            KeyUp(NativeMethods.VkControl)
        };

        _ = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static NativeMethods.INPUT KeyDown(ushort key)
        => new()
        {
            type = 1,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT { wVk = key }
            }
        };

    private static NativeMethods.INPUT KeyUp(ushort key)
        => new()
        {
            type = 1,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = key,
                    dwFlags = NativeMethods.KeyEventFKeyUp
                }
            }
        };
}
