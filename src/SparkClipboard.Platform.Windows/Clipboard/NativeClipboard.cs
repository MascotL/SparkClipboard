using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace SparkClipboard.Platform.Windows.Clipboard;

internal static partial class NativeClipboard
{
    internal const uint CfUnicodeText = 13;
    internal const uint CfText = 1;
    internal const uint CfBitmap = 2;
    internal const uint CfMetafilePict = 3;
    internal const uint CfSylk = 4;
    internal const uint CfDif = 5;
    internal const uint CfTiff = 6;
    internal const uint CfOemText = 7;
    internal const uint CfHDrop = 15;
    internal const uint CfDib = 8;
    internal const uint CfPalette = 9;
    internal const uint CfPenData = 10;
    internal const uint CfRiff = 11;
    internal const uint CfWave = 12;
    internal const uint CfEnhMetafile = 14;
    internal const uint CfLocale = 16;
    internal const uint CfDibV5 = 17;
    internal const uint CfOwnerDisplay = 0x0080;
    internal const uint CfDisplayText = 0x0081;
    internal const uint CfDisplayBitmap = 0x0082;
    internal const uint CfDisplayMetafilePict = 0x0083;
    internal const uint CfDisplayEnhMetafile = 0x008E;
    private const uint GmemMoveable = 0x0002;
    private const uint GmemZeroInit = 0x0040;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenClipboard(nint hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint GetClipboardData(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SetClipboardData(uint format, nint memory);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint EnumClipboardFormats(uint format);

    [DllImport("user32.dll", EntryPoint = "GetClipboardFormatNameW", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern int GetClipboardFormatName(uint format, StringBuilder formatName, int maxCount);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterClipboardFormat(string formatName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalUnlock(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nuint GlobalSize(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial nint GlobalFree(nint memory);

    [DllImport("shell32.dll", EntryPoint = "DragQueryFileW", CharSet = CharSet.Unicode)]
    internal static extern uint DragQueryFile(nint drop, uint index, StringBuilder? path, uint pathLength);

    internal static ClipboardMemory Allocate(ReadOnlySpan<byte> bytes)
    {
        var memory = GlobalAlloc(GmemMoveable | GmemZeroInit, (nuint)bytes.Length);
        if (memory == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalAlloc failed.");
        }

        var pointer = GlobalLock(memory);
        if (pointer == 0)
        {
            GlobalFree(memory);
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalLock failed.");
        }

        try
        {
            Marshal.Copy(bytes.ToArray(), 0, pointer, bytes.Length);
        }
        finally
        {
            GlobalUnlock(memory);
        }

        return new ClipboardMemory(memory);
    }

    internal static byte[] ReadBytes(nint memory)
    {
        if (memory == 0)
        {
            return [];
        }

        var size = checked((int)GlobalSize(memory));
        if (size == 0)
        {
            return [];
        }

        var pointer = GlobalLock(memory);
        if (pointer == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalLock failed.");
        }

        try
        {
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, size);
            return bytes;
        }
        finally
        {
            GlobalUnlock(memory);
        }
    }

    internal sealed class ClipboardSession : IDisposable
    {
        private bool _disposed;

        public ClipboardSession()
        {
            if (!OpenClipboard(0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenClipboard failed.");
            }
        }

        public bool Contains(uint format) => IsClipboardFormatAvailable(format);

        public IEnumerable<uint> EnumerateFormats()
        {
            uint current = 0;
            while ((current = EnumClipboardFormats(current)) != 0)
            {
                yield return current;
            }
        }

        public byte[] GetBytes(uint format) => ReadBytes(GetClipboardData(format));

        public void Empty()
        {
            if (!EmptyClipboard())
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "EmptyClipboard failed.");
            }
        }

        public void Set(uint format, ClipboardMemory memory)
        {
            if (SetClipboardData(format, memory.Detach()) == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SetClipboardData failed.");
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            if (!CloseClipboard())
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CloseClipboard failed.");
            }

            _disposed = true;
        }
    }

    internal sealed class ClipboardMemory : IDisposable
    {
        private nint _memory;

        public ClipboardMemory(nint memory) => _memory = memory;

        public nint Detach()
        {
            var memory = _memory;
            _memory = 0;
            return memory;
        }

        public void Dispose()
        {
            if (_memory != 0)
            {
                GlobalFree(_memory);
                _memory = 0;
            }
        }
    }
}
