using SparkClipboard.Core.History;

namespace SparkClipboard.Core.Clipboard;

public sealed record ClipboardSnapshot
{
    private readonly ClipboardFormatPayload[] _formats;

    public ClipboardSnapshot(
        IReadOnlyList<ClipboardFormatPayload> formats,
        DateTimeOffset capturedAt,
        int maxDescriptionLength = 500,
        ClipboardSourceApplication? sourceApplication = null,
        IReadOnlyList<SourceApplicationIcon>? sourceApplicationIcons = null,
        ClipboardSourceAttribution sourceAttribution = ClipboardSourceAttribution.Unknown)
    {
        ArgumentNullException.ThrowIfNull(formats);
        if (formats.Count == 0)
        {
            throw new ArgumentException("A clipboard snapshot must contain at least one format.", nameof(formats));
        }

        if (maxDescriptionLength < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDescriptionLength));
        }

        _formats = formats
            .OrderBy(format => format.Ordinal)
            .Select(format => new ClipboardFormatPayload(format.Ordinal, format.FormatName, format.Data))
            .ToArray();

        for (var index = 0; index < _formats.Length; index++)
        {
            if (_formats[index].Ordinal != index)
            {
                throw new ArgumentException("Clipboard format ordinals must be contiguous and start at zero.", nameof(formats));
            }
        }

        CapturedAt = capturedAt;
        SourceApplication = sourceApplication;
        SourceAttribution = sourceApplication is null ? ClipboardSourceAttribution.Unknown : sourceAttribution;
        SourceApplicationIcons = sourceApplicationIcons?
            .GroupBy(icon => icon.SizePx)
            .Select(group => group.First())
            .ToArray()
            ?? [];
        var fullDescription = ClipDescriptionBuilder.Build(_formats, int.MaxValue);
        Description = ClipDescriptionBuilder.Build(_formats, maxDescriptionLength);
        IsPreviewTruncated = Description.Length < fullDescription.Length;
        SearchText = ClipSearchTextBuilder.Build(_formats);
        ContentKind = ClipboardContentKindClassifier.Classify(_formats);
    }

    public IReadOnlyList<ClipboardFormatPayload> Formats => _formats;

    public string Description { get; }

    /// <summary>Whether the list presentation text was shortened at capture time.</summary>
    public bool IsPreviewTruncated { get; }

    /// <summary>Complete normalized readable text used by history search; null for non-text clips.</summary>
    public string? SearchText { get; }

    public ClipboardContentKind ContentKind { get; }

    public DateTimeOffset CapturedAt { get; }

    /// <summary>Best-effort foreground application inferred when the clipboard changed.</summary>
    public ClipboardSourceApplication? SourceApplication { get; }

    /// <summary>Reliability of the source application association for this capture.</summary>
    public ClipboardSourceAttribution SourceAttribution { get; }

    public IReadOnlyList<SourceApplicationIcon> SourceApplicationIcons { get; }
}
