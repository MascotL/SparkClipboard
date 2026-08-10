using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using SparkClipboard.Core.Clipboard;

namespace SparkClipboard.Platform.Windows.Clipboard;

/// <summary>Maps the canonical persisted format names to Windows clipboard format ids.</summary>
public static class WindowsClipboardFormatRegistry
{
    private static readonly IReadOnlyDictionary<string, uint> StandardIds = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
    {
        [ClipboardFormatNames.Text] = NativeClipboard.CfText,
        [ClipboardFormatNames.Bitmap] = NativeClipboard.CfBitmap,
        [ClipboardFormatNames.MetafilePict] = NativeClipboard.CfMetafilePict,
        [ClipboardFormatNames.Sylk] = NativeClipboard.CfSylk,
        [ClipboardFormatNames.Dif] = NativeClipboard.CfDif,
        [ClipboardFormatNames.Tiff] = NativeClipboard.CfTiff,
        [ClipboardFormatNames.OemText] = NativeClipboard.CfOemText,
        [ClipboardFormatNames.Dib] = NativeClipboard.CfDib,
        [ClipboardFormatNames.Palette] = NativeClipboard.CfPalette,
        [ClipboardFormatNames.PenData] = NativeClipboard.CfPenData,
        [ClipboardFormatNames.Riff] = NativeClipboard.CfRiff,
        [ClipboardFormatNames.Wave] = NativeClipboard.CfWave,
        [ClipboardFormatNames.UnicodeText] = NativeClipboard.CfUnicodeText,
        [ClipboardFormatNames.EnhMetafile] = NativeClipboard.CfEnhMetafile,
        [ClipboardFormatNames.DropFiles] = NativeClipboard.CfHDrop,
        [ClipboardFormatNames.Locale] = NativeClipboard.CfLocale,
        [ClipboardFormatNames.DibV5] = NativeClipboard.CfDibV5,
        [ClipboardFormatNames.OwnerDisplay] = NativeClipboard.CfOwnerDisplay,
        [ClipboardFormatNames.DisplayText] = NativeClipboard.CfDisplayText,
        [ClipboardFormatNames.DisplayBitmap] = NativeClipboard.CfDisplayBitmap,
        [ClipboardFormatNames.DisplayMetafilePict] = NativeClipboard.CfDisplayMetafilePict,
        [ClipboardFormatNames.DisplayEnhMetafile] = NativeClipboard.CfDisplayEnhMetafile
    };

    private static readonly IReadOnlyDictionary<uint, string> StandardNames = StandardIds
        .ToDictionary(pair => pair.Value, pair => pair.Key);

    public static uint ResolveId(string formatName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formatName);

        return StandardIds.TryGetValue(formatName, out var standardId)
            ? standardId
            : Register(formatName);
    }

    /// <summary>
    /// Returns a durable identity for a standard or registered clipboard format.
    /// A private numeric format without a registered name has no cross-session identity
    /// and must not be persisted for later restoration.
    /// </summary>
    public static string? ResolveName(uint formatId)
    {
        return StandardNames.TryGetValue(formatId, out var standardName)
            ? standardName
            : GetRegisteredName(formatId);
    }

    private static uint Register(string formatName)
    {
        var format = NativeClipboard.RegisterClipboardFormat(formatName);
        if (format == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"RegisterClipboardFormat failed for '{formatName}'.");
        }

        return format;
    }

    private static string? GetRegisteredName(uint formatId)
    {
        var buffer = new StringBuilder(256);
        var length = NativeClipboard.GetClipboardFormatName(formatId, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length) : null;
    }
}
