namespace SparkClipboard.Core.Clipboard;

/// <summary>Controls capture of durable, byte-addressable Windows clipboard formats.</summary>
public sealed record ClipboardCaptureOptions
{
    /// <summary>
    /// Optional inclusive filter. An empty list means every materializable clipboard
    /// format is captured; it is not an instruction to capture nothing.
    /// </summary>
    public IReadOnlyList<string> EnabledFormatNames { get; init; } = [];

    /// <summary>Reject the complete capture when its raw payloads exceed this limit.</summary>
    public long MaximumTotalBytes { get; init; } = 100L * 1024 * 1024;

    public void Validate()
    {
        if (EnabledFormatNames.Any(string.IsNullOrWhiteSpace)
            || EnabledFormatNames.Distinct(StringComparer.Ordinal).Count() != EnabledFormatNames.Count)
        {
            throw new ArgumentException("Clipboard format names must be non-empty and unique.", nameof(EnabledFormatNames));
        }

        if (MaximumTotalBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumTotalBytes));
        }
    }
}
