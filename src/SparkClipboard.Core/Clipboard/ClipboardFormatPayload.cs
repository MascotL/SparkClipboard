namespace SparkClipboard.Core.Clipboard;

public sealed record ClipboardFormatPayload
{
    public ClipboardFormatPayload(int ordinal, string formatName, ReadOnlyMemory<byte> data)
    {
        if (ordinal < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinal));
        }

        if (string.IsNullOrWhiteSpace(formatName))
        {
            throw new ArgumentException("Clipboard format name is required.", nameof(formatName));
        }

        if (data.IsEmpty)
        {
            throw new ArgumentException("Clipboard format data is required.", nameof(data));
        }

        Ordinal = ordinal;
        FormatName = formatName;
        Data = data.ToArray();
    }

    public int Ordinal { get; }

    public string FormatName { get; }

    public ReadOnlyMemory<byte> Data { get; }
}
