using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SparkClipboard.Platform.Windows.Native;

internal static class Win32ExceptionFactory
{
    public static Win32Exception Create(string operation)
        => new(Marshal.GetLastWin32Error(), operation);
}
