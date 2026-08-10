using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SparkClipboard.Platform.Windows.Native;

/// <summary>
/// A message-only Win32 window for receiving system notifications without a UI framework.
/// The creator must run <see cref="RunMessageLoop"/> on the owning thread.
/// </summary>
public sealed class NativeMessageWindow : IDisposable
{
    private const string WindowClassName = "SparkClipboard.NativeMessageWindow";
    private static readonly ConcurrentDictionary<nint, NativeMessageWindow> Windows = [];
    private static readonly NativeMethods.WindowProc WindowProcedure = StaticWindowProcedure;
    private static readonly object ClassRegistrationGate = new();
    private static bool _windowClassRegistered;
    private readonly bool _postQuitMessageOnDestroy;
    private bool _disposed;

    public NativeMessageWindow(bool postQuitMessageOnDestroy = false)
    {
        _postQuitMessageOnDestroy = postQuitMessageOnDestroy;
        EnsureWindowClassRegistered();
        Handle = NativeMethods.CreateWindowEx(
            0,
            WindowClassName,
            null,
            0,
            0,
            0,
            0,
            0,
            NativeMethods.HwndMessage,
            0,
            0,
            0);

        if (Handle == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx for message-only window failed.");
        }

        if (!Windows.TryAdd(Handle, this))
        {
            NativeMethods.DestroyWindow(Handle);
            throw new InvalidOperationException("Could not register the native message window.");
        }
    }

    public nint Handle { get; }

    public event EventHandler<NativeWindowMessageEventArgs>? MessageReceived;

    public void RequestClose()
    {
        if (!_disposed && !NativeMethods.PostMessage(Handle, NativeMethods.WmClose, 0, 0))
        {
            throw Win32ExceptionFactory.Create("PostMessage(WM_CLOSE) failed.");
        }
    }

    public static void RunMessageLoop()
    {
        while (true)
        {
            var result = NativeMethods.GetMessage(out var message, 0, 0, 0);
            if (result == -1)
            {
                throw Win32ExceptionFactory.Create("GetMessage failed.");
            }

            if (result == 0)
            {
                return;
            }

            NativeMethods.TranslateMessage(ref message);
            NativeMethods.DispatchMessage(ref message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (!NativeMethods.DestroyWindow(Handle))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 1400) // ERROR_INVALID_WINDOW_HANDLE: it was already destroyed by WM_CLOSE.
            {
                throw new Win32Exception(error, "DestroyWindow failed.");
            }
        }

        Windows.TryRemove(Handle, out _);
        _disposed = true;
    }

    private static void EnsureWindowClassRegistered()
    {
        lock (ClassRegistrationGate)
        {
            if (_windowClassRegistered)
            {
                return;
            }

            var windowClass = new NativeMethods.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
                lpfnWndProc = WindowProcedure,
                lpszClassName = WindowClassName
            };

            if (NativeMethods.RegisterClassEx(ref windowClass) == 0)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 1410) // ERROR_CLASS_ALREADY_EXISTS
                {
                    throw new Win32Exception(error, "RegisterClassEx failed.");
                }
            }

            _windowClassRegistered = true;
        }
    }

    private static nint StaticWindowProcedure(nint hwnd, uint message, nint wParam, nint lParam)
    {
        Windows.TryGetValue(hwnd, out var window);
        if (window is not null)
        {
            window.MessageReceived?.Invoke(window, new NativeWindowMessageEventArgs(hwnd, message, wParam, lParam));
        }

        if (message == NativeMethods.WmDestroy)
        {
            Windows.TryRemove(hwnd, out _);
            if (window?._postQuitMessageOnDestroy == true)
            {
                NativeMethods.PostQuitMessage(0);
            }
        }

        return NativeMethods.DefWindowProc(hwnd, message, wParam, lParam);
    }
}

public sealed class NativeWindowMessageEventArgs(nint hwnd, uint message, nint wParam, nint lParam) : EventArgs
{
    public nint Hwnd { get; } = hwnd;
    public uint Message { get; } = message;
    public nint WParam { get; } = wParam;
    public nint LParam { get; } = lParam;
}
