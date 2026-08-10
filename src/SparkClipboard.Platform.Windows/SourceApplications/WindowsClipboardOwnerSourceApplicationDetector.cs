using System.Runtime.InteropServices;
using System.Text;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Platform.Windows.SourceApplications;

/// <summary>
/// Resolves the Windows clipboard owner at notification time. A foreground window is never used
/// as a fallback because it would incorrectly attribute background clipboard writers.
/// </summary>
public sealed partial class WindowsClipboardOwnerSourceApplicationDetector : ISourceApplicationDetector
{
    public ClipboardSourceDetection DetectClipboardSource()
    {
        var window = GetClipboardOwner();
        if (window == 0)
        {
            return ClipboardSourceDetection.Unknown;
        }

        _ = GetWindowThreadProcessId(window, out var processId);
        if (processId == 0)
        {
            return ClipboardSourceDetection.Unknown;
        }

        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == 0)
        {
            return ClipboardSourceDetection.Unknown;
        }

        try
        {
            var buffer = new StringBuilder(32768);
            var length = (uint)buffer.Capacity;
            if (!QueryFullProcessImageName(process, 0, buffer, ref length) || length == 0)
            {
                return ClipboardSourceDetection.Unknown;
            }

            var path = Path.GetFullPath(buffer.ToString());
            var name = Path.GetFileNameWithoutExtension(path);
            return ClipboardSourceDetection.FromClipboardOwner(new ClipboardSourceApplication(
                path,
                string.IsNullOrWhiteSpace(name) ? path : name,
                SourceApplicationPlatform.Windows));
        }
        catch (ArgumentException)
        {
            return ClipboardSourceDetection.Unknown;
        }
        catch (NotSupportedException)
        {
            return ClipboardSourceDetection.Unknown;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [LibraryImport("user32.dll")]
    private static partial nint GetClipboardOwner();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder exeName, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
