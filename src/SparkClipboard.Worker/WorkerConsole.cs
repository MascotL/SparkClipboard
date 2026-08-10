using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace SparkClipboard.Worker;

internal static class WorkerConsole
{
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const int StandardOutputHandle = -11;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GetConsoleWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int standardHandle);

    internal static void EnsureAttached()
    {
        var standardOutput = GetStdHandle(StandardOutputHandle);
        if (GetConsoleWindow() == 0
            && standardOutput is 0 or -1
            && !AttachConsole(AttachParentProcess)
            && !AllocConsole())
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Unable to create a logging console.");
        }

        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
    }
}
