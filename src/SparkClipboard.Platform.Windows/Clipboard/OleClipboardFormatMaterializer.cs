using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace SparkClipboard.Platform.Windows.Clipboard;

/// <summary>
/// Materializes delayed OLE clipboard formats into durable bytes while the source
/// data object is still available. Only HGLOBAL and IStream are intentionally
/// supported: neither COM references nor native graphics handles may escape this
/// capture operation into the history database.
/// </summary>
internal sealed partial class OleClipboardFormatMaterializer : IDisposable
{
    private const int SOk = 0;
    private const int SFalse = 1;
    private const int StreamSeekSet = 0;
    private const int StatFlagNoname = 1;
    private IDataObject? _dataObject;
    private readonly bool _oleInitialized;

    public OleClipboardFormatMaterializer()
    {
        var result = OleInitialize(0);
        _oleInitialized = result is SOk or SFalse;
        if (!_oleInitialized)
        {
            Marshal.ThrowExceptionForHR(result);
        }
    }

    public bool TryGetBytes(uint formatId, long maximumBytes, out byte[]? bytes, out string? skipReason)
    {
        bytes = null;
        skipReason = null;

        if (maximumBytes <= 0)
        {
            throw new ClipboardFormatTooLargeException();
        }

        try
        {
            _dataObject ??= GetClipboardDataObject();
            var format = new FORMATETC
            {
                // CLIPFORMAT is an unsigned 16-bit identifier. Registered formats
                // are commonly in 0xC000..0xFFFF and must retain those bit patterns.
                cfFormat = unchecked((short)formatId),
                dwAspect = DVASPECT.DVASPECT_CONTENT,
                lindex = -1,
                tymed = TYMED.TYMED_HGLOBAL | TYMED.TYMED_ISTREAM
            };

            _dataObject.GetData(ref format, out var medium);
            try
            {
                switch (medium.tymed)
                {
                    case TYMED.TYMED_HGLOBAL:
                        bytes = NativeClipboard.ReadBytes(medium.unionmember);
                        if (bytes.LongLength > maximumBytes)
                        {
                            throw new ClipboardFormatTooLargeException();
                        }

                        return bytes.Length > 0;

                    case TYMED.TYMED_ISTREAM:
                        bytes = ReadStream(medium.unionmember, maximumBytes);
                        return bytes.Length > 0;

                    default:
                        skipReason = $"OLE returned unsupported storage medium {medium.tymed}";
                        return false;
                }
            }
            finally
            {
                ReleaseStgMedium(ref medium);
            }
        }
        catch (ClipboardFormatTooLargeException)
        {
            throw;
        }
        catch (COMException ex)
        {
            skipReason = $"OLE data is unavailable (0x{ex.HResult:X8})";
            return false;
        }
        catch (Win32Exception ex)
        {
            skipReason = ex.Message;
            return false;
        }
    }

    public void Dispose()
    {
        if (_dataObject is not null && Marshal.IsComObject(_dataObject))
        {
            _ = Marshal.ReleaseComObject(_dataObject);
        }

        _dataObject = null;
        if (_oleInitialized)
        {
            OleUninitialize();
        }
    }

    private static IDataObject GetClipboardDataObject()
    {
        var result = OleGetClipboard(out var dataObject);
        if (result < 0)
        {
            Marshal.ThrowExceptionForHR(result);
        }

        return dataObject ?? throw new COMException("OleGetClipboard returned no IDataObject.");
    }

    private static byte[] ReadStream(nint streamPointer, long maximumBytes)
    {
        var stream = (IStream)Marshal.GetObjectForIUnknown(streamPointer);
        try
        {
            stream.Stat(out var stat, StatFlagNoname);
            if (stat.cbSize <= 0)
            {
                return [];
            }

            if (stat.cbSize > maximumBytes || stat.cbSize > int.MaxValue)
            {
                throw new ClipboardFormatTooLargeException();
            }

            var bytes = new byte[checked((int)stat.cbSize)];
            stream.Seek(0, StreamSeekSet, 0);
            var offset = 0;
            while (offset < bytes.Length)
            {
                var count = Math.Min(64 * 1024, bytes.Length - offset);
                var target = new byte[count];
                var readPointer = Marshal.AllocHGlobal(sizeof(int));
                try
                {
                    stream.Read(target, count, readPointer);
                    var read = Marshal.ReadInt32(readPointer);
                    if (read <= 0 || read > count)
                    {
                        throw new EndOfStreamException("OLE clipboard stream returned an invalid byte count.");
                    }

                    Buffer.BlockCopy(target, 0, bytes, offset, read);
                    offset += read;
                }
                finally
                {
                    Marshal.FreeHGlobal(readPointer);
                }
            }

            return bytes;
        }
        finally
        {
            if (Marshal.IsComObject(stream))
            {
                _ = Marshal.ReleaseComObject(stream);
            }
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int OleInitialize(nint reserved);

    [LibraryImport("ole32.dll")]
    private static partial void OleUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int OleGetClipboard([MarshalAs(UnmanagedType.Interface)] out IDataObject? dataObject);

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}

internal sealed class ClipboardFormatTooLargeException : Exception;
