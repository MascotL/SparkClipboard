using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SparkClipboard.Core.Clipboard;

/// <summary>Builds the complete human-readable text used by history search and plain-text paste.</summary>
public static partial class ClipSearchTextBuilder
{
    public static string? Build(IReadOnlyList<ClipboardFormatPayload> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);

        return Normalize(ReadUnicode(formats)
            ?? ReadAnsi(formats)
            ?? ReadHtml(formats)
            ?? ReadRtf(formats)
            ?? ReadDropFileNames(formats));
    }

    private static string? ReadUnicode(IReadOnlyList<ClipboardFormatPayload> formats)
        => ReadNullTerminated(formats, ClipboardFormatNames.UnicodeText, Encoding.Unicode, isUnicode: true);

    private static string? ReadAnsi(IReadOnlyList<ClipboardFormatPayload> formats)
        => ReadNullTerminated(formats, ClipboardFormatNames.Text, Encoding.Default, isUnicode: false);

    private static string? ReadHtml(IReadOnlyList<ClipboardFormatPayload> formats)
    {
        var format = Find(formats, ClipboardFormatNames.Html);
        if (format is null) return null;
        var html = ReadBytes(format.Data.Span, Encoding.UTF8, isUnicode: false);
        return WebUtility.HtmlDecode(HtmlTagRegex().Replace(html, " "));
    }

    private static string? ReadRtf(IReadOnlyList<ClipboardFormatPayload> formats)
    {
        var format = Find(formats, ClipboardFormatNames.RichText);
        if (format is null) return null;
        var rtf = ReadBytes(format.Data.Span, Encoding.Default, isUnicode: false);
        var withoutHexEscapes = RtfHexEscapeRegex().Replace(rtf, " ");
        return RtfControlWordRegex().Replace(withoutHexEscapes, " ").Replace("{", string.Empty).Replace("}", string.Empty);
    }

    private static string? ReadDropFileNames(IReadOnlyList<ClipboardFormatPayload> formats)
    {
        var format = Find(formats, ClipboardFormatNames.DropFiles);
        if (format is null) return null;
        var names = ClipDescriptionBuilder.ReadDropFiles(format.Data.Span)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name));
        return string.Join('\n', names);
    }

    private static string? ReadNullTerminated(IReadOnlyList<ClipboardFormatPayload> formats, string formatName, Encoding encoding, bool isUnicode)
    {
        var format = Find(formats, formatName);
        return format is null ? null : ReadBytes(format.Data.Span, encoding, isUnicode);
    }

    private static ClipboardFormatPayload? Find(IReadOnlyList<ClipboardFormatPayload> formats, string formatName)
        => formats.FirstOrDefault(format => string.Equals(format.FormatName, formatName, StringComparison.OrdinalIgnoreCase));

    private static string ReadBytes(ReadOnlySpan<byte> bytes, Encoding encoding, bool isUnicode)
    {
        var length = isUnicode ? bytes.Length - bytes.Length % 2 : bytes.Length;
        if (isUnicode)
        {
            for (var index = 0; index + 1 < length; index += 2)
            {
                if (bytes[index] != 0 || bytes[index + 1] != 0) continue;
                length = index;
                break;
            }
        }
        else
        {
            var nullIndex = bytes.IndexOf((byte)0);
            if (nullIndex >= 0) length = nullIndex;
        }

        return encoding.GetString(bytes[..length]);
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        return normalized.Length == 0 ? null : normalized;
    }

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex("\\\\'[0-9a-fA-F]{2}", RegexOptions.CultureInvariant)]
    private static partial Regex RtfHexEscapeRegex();

    [GeneratedRegex("\\\\[a-zA-Z]+-?\\d* ?", RegexOptions.CultureInvariant)]
    private static partial Regex RtfControlWordRegex();
}
