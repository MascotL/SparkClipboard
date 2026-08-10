namespace SparkClipboard.Core.History;

public sealed record ClipboardClip
{
    public const double NotSticky = -2147483647d;

    public long Id { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required string Description { get; init; }

    public required uint Crc32 { get; init; }

    public bool IsFavorite { get; init; }

    public DateTimeOffset? FavoritedAt { get; init; }

    public ClipboardContentKind ContentKind { get; init; } = ClipboardContentKind.Text;

    public bool IsPreviewTruncated { get; init; }

    public bool IsPinned => StickyClipOrder != NotSticky;

    /// <summary>Internal source application identity (Windows executable path); never send to UI.</summary>
    public string? SourceAppId { get; init; }

    /// <summary>Reliability of the per-clip source attribution.</summary>
    public ClipboardSourceAttribution SourceAttribution { get; init; } = ClipboardSourceAttribution.Unknown;

    public int Shortcut { get; init; }

    public bool DontAutoDelete { get; init; }

    public bool IsGroup { get; init; }

    public long ParentId { get; init; } = -1;

    public string? QuickPasteText { get; init; }

    public double ClipOrder { get; init; }

    public double ClipGroupOrder { get; init; }

    public bool GlobalShortcut { get; init; }

    public required DateTimeOffset LastPasteAt { get; init; }

    public double StickyClipOrder { get; init; } = NotSticky;

    public double StickyClipGroupOrder { get; init; } = NotSticky;

    public int MoveToGroupShortcut { get; init; }

    public bool GlobalMoveToGroupShortcut { get; init; }
}
