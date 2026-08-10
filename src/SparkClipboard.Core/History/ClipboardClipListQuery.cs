namespace SparkClipboard.Core.History;

public sealed record ClipboardClipListQuery
{
    public int Take { get; init; } = 100;

    public int Skip { get; init; }

    /// <summary>Public UUID for a source-app filter; never an executable path.</summary>
    public string? SourceAppPublicId { get; init; }

    /// <summary>UI-safe source app IDs. When set, matches any of the supplied applications.</summary>
    public IReadOnlyList<string>? SourceAppPublicIds { get; init; }

    public bool FavoriteOnly { get; init; }

    public bool PinnedOnly { get; init; }

    /// <summary>Optional history keyword. Storage selects a safe short- or long-keyword strategy.</summary>
    public string? SearchKeyword { get; init; }

    /// <summary>Optional mutually exclusive presentation categories to include.</summary>
    public IReadOnlyList<ClipboardContentKind>? ContentKinds { get; init; }
}
