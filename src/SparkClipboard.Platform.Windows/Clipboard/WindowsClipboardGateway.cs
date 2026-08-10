using System.ComponentModel;
using System.Text;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Ports;
using SparkClipboard.Platform.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace SparkClipboard.Platform.Windows.Clipboard;

/// <summary>Captures and restores ordered byte-addressable Windows clipboard formats.</summary>
public sealed class WindowsClipboardGateway : IClipboardSnapshotGateway, IDisposable
{
    private readonly StaThreadRunner _staRunner;
    private readonly WindowsClipboardOptions _options;
    private readonly uint _selfWriteFormat;
    private readonly ILogger<WindowsClipboardGateway> _logger;
    private string? _lastSelfWriteToken;
    private bool _ownsRunner;

    public WindowsClipboardGateway(WindowsClipboardOptions? options = null, StaThreadRunner? staRunner = null, ILogger<WindowsClipboardGateway>? logger = null)
    {
        _options = options ?? new WindowsClipboardOptions();
        _staRunner = staRunner ?? new StaThreadRunner("SparkClipboard Clipboard STA");
        _ownsRunner = staRunner is null;
        _logger = logger ?? NullLogger<WindowsClipboardGateway>.Instance;
        _selfWriteFormat = WindowsClipboardFormatRegistry.ResolveId(_options.SelfWriteFormatName);
    }

    public Task<ClipboardSnapshotReadResult> TryCaptureSnapshotAsync(
        ClipboardCaptureOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        return _staRunner.InvokeAsync(() => WithRetry(() => ReadSnapshot(options)), cancellationToken);
    }

    public Task RestoreSnapshotAsync(
        ClipboardSnapshot snapshot,
        bool markAsSelfWrite = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return _staRunner.InvokeAsync(() => WithRetry(() => WriteData(markAsSelfWrite, session =>
        {
            foreach (var format in snapshot.Formats)
            {
                SetBytes(session, WindowsClipboardFormatRegistry.ResolveId(format.FormatName), format.Data.ToArray());
            }
        })), cancellationToken);
    }

    public void Dispose()
    {
        if (_ownsRunner)
        {
            _staRunner.Dispose();
            _ownsRunner = false;
        }
    }

    private ClipboardSnapshotReadResult ReadSnapshot(ClipboardCaptureOptions options)
    {
        using var session = new NativeClipboard.ClipboardSession();
        using var oleMaterializer = new OleClipboardFormatMaterializer();
        var isSelfWrite = IsSelfWrite(session);
        var formats = new List<ClipboardFormatPayload>();
        long totalBytes = 0;

        foreach (var formatId in session.EnumerateFormats())
        {
            if (formatId == _selfWriteFormat)
            {
                continue;
            }

            var formatName = WindowsClipboardFormatRegistry.ResolveName(formatId);
            if (formatName is null)
            {
                _logger.LogDebug("Skipped clipboard format id {FormatId}: it has no durable standard or registered name.", formatId);
                continue;
            }

            if (options.EnabledFormatNames.Count > 0
                && !options.EnabledFormatNames.Contains(formatName, StringComparer.OrdinalIgnoreCase))
            {
                _logger.LogDebug("Skipped clipboard format {FormatName}: excluded by capture filter.", formatName);
                continue;
            }

            if (IsHandleBackedOrOwnerDisplayFormat(formatId))
            {
                _logger.LogDebug("Skipped clipboard format {FormatName}: its native handle is not safely durable as an HGLOBAL payload.", formatName);
                continue;
            }

            byte[] data = [];
            string? oleSkipReason = null;
            try
            {
                data = session.GetBytes(formatId);
            }
            catch (Win32Exception ex)
            {
                _logger.LogDebug(ex, "Native HGLOBAL materialization failed for clipboard format {FormatName}; trying OLE data object.", formatName);
                data = [];
            }

            if (data.Length == 0)
            {
                try
                {
                    if (!oleMaterializer.TryGetBytes(formatId, options.MaximumTotalBytes - totalBytes, out var recoveredData, out oleSkipReason))
                    {
                        _logger.LogDebug("Skipped clipboard format {FormatName}: {Reason}.", formatName, oleSkipReason ?? "it contains no durable bytes");
                        continue;
                    }

                    data = recoveredData!;
                }
                catch (ClipboardFormatTooLargeException)
                {
                    _logger.LogWarning("Rejected clipboard capture because OLE clipboard format {FormatName} exceeded the {MaximumBytes} byte limit.", formatName, options.MaximumTotalBytes);
                    return new ClipboardSnapshotReadResult(null, isSelfWrite);
                }
            }

            totalBytes = checked(totalBytes + data.LongLength);
            if (totalBytes > options.MaximumTotalBytes)
            {
                _logger.LogWarning("Rejected clipboard capture after {TotalBytes} bytes exceeded the {MaximumBytes} byte limit.", totalBytes, options.MaximumTotalBytes);
                return new ClipboardSnapshotReadResult(null, isSelfWrite);
            }

            formats.Add(new ClipboardFormatPayload(formats.Count, formatName, data));
        }

        return formats.Count == 0
            ? new ClipboardSnapshotReadResult(null, isSelfWrite)
            : CreateReadResult(formats, isSelfWrite);
    }

    private void WriteData(bool markAsSelfWrite, Action<NativeClipboard.ClipboardSession> addContent)
    {
        using var session = new NativeClipboard.ClipboardSession();
        session.Empty();
        addContent(session);
        if (markAsSelfWrite)
        {
            _lastSelfWriteToken = Guid.NewGuid().ToString("N");
            SetBytes(session, _selfWriteFormat, Encoding.Unicode.GetBytes(_lastSelfWriteToken + '\0'));
        }
    }

    private bool IsSelfWrite(NativeClipboard.ClipboardSession session)
    {
        if (_lastSelfWriteToken is null || !session.Contains(_selfWriteFormat))
        {
            return false;
        }

        return string.Equals(ReadNullTerminatedUnicode(session.GetBytes(_selfWriteFormat)), _lastSelfWriteToken, StringComparison.Ordinal);
    }

    private T WithRetry<T>(Func<T> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Win32Exception) when (attempt < _options.RetryCount)
            {
                _logger.LogDebug("Windows clipboard is busy; retrying capture or restore attempt {Attempt}.", attempt + 1);
                Thread.Sleep(_options.RetryDelay);
            }
        }
    }

    private void WithRetry(Action action)
        => WithRetry(() =>
        {
            action();
            return true;
        });

    private static void SetBytes(NativeClipboard.ClipboardSession session, uint format, byte[] bytes)
    {
        using var memory = NativeClipboard.Allocate(bytes);
        session.Set(format, memory);
    }

    private static bool IsHandleBackedOrOwnerDisplayFormat(uint format)
        => format is NativeClipboard.CfBitmap
            or NativeClipboard.CfMetafilePict
            or NativeClipboard.CfPalette
            or NativeClipboard.CfEnhMetafile
            or NativeClipboard.CfOwnerDisplay
            or NativeClipboard.CfDisplayBitmap
            or NativeClipboard.CfDisplayMetafilePict
            or NativeClipboard.CfDisplayEnhMetafile;

    private ClipboardSnapshotReadResult CreateReadResult(IReadOnlyList<ClipboardFormatPayload> formats, bool isSelfWrite)
    {
        var snapshot = new ClipboardSnapshot(formats, DateTimeOffset.UtcNow);
        _logger.LogDebug("Captured {FormatCount} clipboard formats and {TotalBytes} bytes.", snapshot.Formats.Count, snapshot.Formats.Sum(format => format.Data.Length));
        return new ClipboardSnapshotReadResult(snapshot, isSelfWrite);
    }

    private static string ReadNullTerminatedUnicode(byte[] bytes)
    {
        var length = bytes.Length - bytes.Length % 2;
        for (var index = 0; index + 1 < length; index += 2)
        {
            if (bytes[index] == 0 && bytes[index + 1] == 0)
            {
                length = index;
                break;
            }
        }

        return Encoding.Unicode.GetString(bytes, 0, length);
    }
}
