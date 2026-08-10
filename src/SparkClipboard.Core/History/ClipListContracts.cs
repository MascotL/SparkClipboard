using System.Text.Json.Serialization;

namespace SparkClipboard.Core.History;

/// <summary>UI-safe request for a history or favorites page. Cursor snapshots are added by the Worker host.</summary>
public sealed record ClipListRequest
{
    public int PageSize { get; init; } = 50;
    public string? SnapshotId { get; init; }
    public string? Cursor { get; init; }
    public IReadOnlyList<ClipboardContentKind>? Categories { get; init; }
    public string? Keyword { get; init; }
    public IReadOnlyList<string>? SourceAppIds { get; init; }
    public bool PinnedOnly { get; init; }
}

public sealed record ClipListPage(IReadOnlyList<ClipListItem> Items, string SnapshotId, string? NextCursor, bool HasMore);
public sealed record ClipDeleteResult(string Id, bool Deleted);

public sealed record ClipListItem(
    string Id,
    ClipboardContentKind Category,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? FavoritedAt,
    bool IsPinned,
    bool IsFavorite,
    ClipFormatSummary Format,
    ClipSourceApplication? SourceApp,
    ClipPreview Preview,
    ClipCapabilities Capabilities);

public sealed record ClipFormatSummary(ClipPrimaryFormat Primary, IReadOnlyList<string> AvailableRawNames, long TotalBytes);
/// <summary>Raw Windows/registered clipboard format name. UI owns any human-readable label mapping.</summary>
public sealed record ClipPrimaryFormat(string RawName);
/// <summary>UI-safe source metadata. Attribution is optional v1 metadata; executable paths never cross IPC.</summary>
public sealed record ClipSourceApplication(string Id, string Name, string? Icon16Key, string Attribution);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextClipPreview), "text")]
[JsonDerivedType(typeof(ImageClipPreview), "image")]
[JsonDerivedType(typeof(FileClipPreview), "file")]
public abstract record ClipPreview;
public sealed record TextClipPreview(string Text, bool IsTruncated) : ClipPreview;
/// <summary>Image-card metadata. RawByteSize is the selected PNG/DIB BLOB length in bytes, never the thumbnail or whole Clip size.</summary>
public sealed record ImageClipPreview(string? ThumbnailKey, string? ThumbnailVersion, int? Width, int? Height, long RawByteSize) : ClipPreview;
public sealed record FileClipPreview(int TotalCount, int ShownCount, bool HasMore, IReadOnlyList<FileClipPreviewEntry> Entries) : ClipPreview;
public sealed record FileClipPreviewEntry(string EntryId, string Name, string Type, string? Extension, bool Exists);

public sealed record ClipCapabilities(
    bool CanPaste,
    bool CanCopyAsPlainText,
    bool CanRevealOriginal,
    bool HasRecoveryCopy,
    bool CanOpenLink,
    bool CanSearchWeb);
