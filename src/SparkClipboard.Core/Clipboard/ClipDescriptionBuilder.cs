using System.Text;

namespace SparkClipboard.Core.Clipboard;

public static class ClipDescriptionBuilder
{
    public static string Build(IReadOnlyList<ClipboardFormatPayload> formats, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(formats);

        var unicode = formats.FirstOrDefault(format =>
            string.Equals(format.FormatName, ClipboardFormatNames.UnicodeText, StringComparison.OrdinalIgnoreCase));
        if (unicode is not null)
        {
            return Limit(ReadNullTerminatedUnicode(unicode.Data.Span), maxLength);
        }

        var text = formats.FirstOrDefault(format =>
            string.Equals(format.FormatName, ClipboardFormatNames.Text, StringComparison.OrdinalIgnoreCase));
        if (text is not null)
        {
            return Limit(ReadNullTerminatedAnsi(text.Data.Span), maxLength);
        }

        var dropFiles = formats.FirstOrDefault(format =>
            string.Equals(format.FormatName, ClipboardFormatNames.DropFiles, StringComparison.OrdinalIgnoreCase));
        if (dropFiles is not null)
        {
            var paths = ReadDropFiles(dropFiles.Data.Span).Take(5).ToArray();
            if (paths.Length > 0)
            {
                var prefix = paths.Length == 1 ? "Copied File - " : "Copied Files - ";
                var description = prefix + string.Join("\n", paths.Select(path => $"{Path.GetFileName(path)} - {path}"));
                return Limit(description, maxLength);
            }
        }

        return Limit(formats[0].FormatName, maxLength);
    }

    public static IReadOnlyList<string> ReadDropFiles(ReadOnlySpan<byte> data)
    {
        if (data.Length < 20)
        {
            return [];
        }

        var offset = BitConverter.ToInt32(data[..4]);
        var wide = BitConverter.ToInt32(data.Slice(16, 4)) != 0;
        if (offset < 20 || offset >= data.Length)
        {
            return [];
        }

        return wide
            ? SplitNullTerminated(Encoding.Unicode.GetString(data[offset..]))
            : SplitNullTerminated(Encoding.Default.GetString(data[offset..]));
    }

    public static byte[] BuildDropFiles(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0 || paths.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one non-empty path is required.", nameof(paths));
        }

        var names = string.Join('\0', paths) + "\0\0";
        var namesBytes = Encoding.Unicode.GetBytes(names);
        var bytes = new byte[20 + namesBytes.Length];
        BitConverter.GetBytes((uint)20).CopyTo(bytes, 0);
        BitConverter.GetBytes(1).CopyTo(bytes, 16);
        namesBytes.CopyTo(bytes, 20);
        return bytes;
    }

    private static string ReadNullTerminatedUnicode(ReadOnlySpan<byte> data)
    {
        var length = data.Length - data.Length % 2;
        for (var index = 0; index + 1 < length; index += 2)
        {
            if (data[index] == 0 && data[index + 1] == 0)
            {
                length = index;
                break;
            }
        }

        return Encoding.Unicode.GetString(data[..length]);
    }

    private static string ReadNullTerminatedAnsi(ReadOnlySpan<byte> data)
    {
        var length = data.IndexOf((byte)0);
        return Encoding.Default.GetString(length < 0 ? data : data[..length]);
    }

    private static IReadOnlyList<string> SplitNullTerminated(string value)
        => value.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static string Limit(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];
}
