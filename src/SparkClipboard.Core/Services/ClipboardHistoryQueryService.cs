using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Core.Services;

/// <summary>Maps persisted clipboard records to safe list-card DTOs. It never returns raw data or absolute paths.</summary>
public sealed class ClipboardHistoryQueryService : IClipboardHistoryQueryService
{
    private const int MaximumPageSize = 100;
    private const int SnapshotQueryLimit = 5000;
    // Cards intentionally preview only the first two entries; the complete path list remains
    // persisted for paste/recovery and can later be exposed by a dedicated detail API.
    private const int FilePreviewLimit = 2;
    private static readonly TimeSpan SnapshotLifetime = TimeSpan.FromMinutes(5);
    private readonly IClipboardClipStore _store;
    private readonly IClipboardCardResourceProvider? _resources;
    private readonly IClipboardPresentationPolicy _presentationPolicy;
    private readonly Dictionary<string, PageSnapshot> _snapshots = [];
    private readonly object _snapshotGate = new();

    public ClipboardHistoryQueryService(IClipboardClipStore store, IClipboardCardResourceProvider? resources = null, IClipboardPresentationPolicy? presentationPolicy = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _resources = resources;
        _presentationPolicy = presentationPolicy ?? new OrderedClipboardPresentationPolicy();
        _presentationPolicy.Changed += (_, _) => InvalidateSnapshots();
    }

    public Task<ClipListPage> ListHistoryAsync(ClipListRequest request, CancellationToken cancellationToken = default)
        => ListAsync(request, favoriteOnly: false, cancellationToken);

    public Task<ClipListPage> ListFavoritesAsync(ClipListRequest request, CancellationToken cancellationToken = default)
        => ListAsync(request, favoriteOnly: true, cancellationToken);

    public Task<ClipListItem> GetItemAsync(string id, CancellationToken cancellationToken = default)
        => GetCardAsync(ParseClipId(id), favoriteList: false, cancellationToken);

    public async Task<ClipListItem> SetFavoriteAsync(string id, bool value, CancellationToken cancellationToken = default)
    {
        var clipId = ParseClipId(id);
        if (!await _store.SetFavoriteAsync(clipId, value, cancellationToken)) throw new KeyNotFoundException("NOT_FOUND");
        return await GetCardAsync(clipId, favoriteList: false, cancellationToken);
    }

    public async Task<ClipListItem> SetPinnedAsync(string id, bool value, CancellationToken cancellationToken = default)
    {
        var clipId = ParseClipId(id);
        if (!await _store.SetPinnedAsync(clipId, value, cancellationToken)) throw new KeyNotFoundException("NOT_FOUND");
        return await GetCardAsync(clipId, favoriteList: false, cancellationToken);
    }

    public async Task<ClipDeleteResult> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        var clipId = ParseClipId(id);
        if (!await _store.QueueDeletionAsync(clipId, cancellationToken)) throw new KeyNotFoundException("NOT_FOUND");
        return new ClipDeleteResult(id, true);
    }

    private async Task<ClipListPage> ListAsync(ClipListRequest request, bool favoriteOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var take = Math.Clamp(request.PageSize, 1, MaximumPageSize);
        var fingerprint = BuildFingerprint(request, favoriteOnly);
        var snapshot = GetSnapshot(request.SnapshotId, fingerprint);
        if (snapshot is null)
        {
            var query = new ClipboardClipListQuery
            {
                Take = SnapshotQueryLimit,
                FavoriteOnly = favoriteOnly,
                PinnedOnly = request.PinnedOnly,
                SearchKeyword = request.Keyword,
                SourceAppPublicIds = request.SourceAppIds
            };
            var clips = await _store.ListAsync(query, cancellationToken);
            var records = new List<SnapshotRecord>(clips.Count);
            foreach (var clip in clips)
            {
                var captured = await _store.LoadSnapshotAsync(clip.Id, cancellationToken);
                if (captured is not null) records.Add(new SnapshotRecord(clip, captured));
            }
            if (request.Categories is { Count: > 0 })
            {
                var requestedCategories = request.Categories.ToHashSet();
                records = records.Where(record => requestedCategories.Contains(_presentationPolicy.Select(record.Snapshot.Formats).Category)).ToList();
            }
            snapshot = CreateSnapshot(fingerprint, records);
        }

        var offset = ParseCursor(request.Cursor);
        if (offset < 0 || offset > snapshot.Records.Count) throw new InvalidOperationException("SNAPSHOT_EXPIRED");
        var recordsForPage = snapshot.Records.Skip(offset).Take(take).ToArray();
        var cards = new List<ClipListItem>(recordsForPage.Length);
        foreach (var record in recordsForPage)
        {
            cards.Add(await MapAsync(record.Clip, record.Snapshot, favoriteOnly, cancellationToken));
        }
        var nextOffset = offset + recordsForPage.Length;
        var hasMore = nextOffset < snapshot.Records.Count;
        return new ClipListPage(cards, snapshot.Id, hasMore ? EncodeCursor(nextOffset) : null, hasMore);
    }

    private async Task<ClipListItem> MapAsync(ClipboardClip clip, ClipboardSnapshot snapshot, bool favoriteList, CancellationToken cancellationToken)
    {
        var formats = snapshot.Formats;
        var presentation = _presentationPolicy.Select(formats);
        var primary = presentation.PrimaryFormat;
        var plainText = snapshot.SearchText;
        var files = presentation.Category == ClipboardContentKind.File ? BuildFilePreview(clip.Id, formats) : null;
        ClipPreview preview = presentation.Category switch
        {
            ClipboardContentKind.File => files!,
            ClipboardContentKind.Image => _resources?.DescribeImage(clip.Id, primary) ?? new ImageClipPreview(null, null, 1, 1, primary.Data.Length),
            _ => new TextClipPreview(clip.Description, snapshot.IsPreviewTruncated)
        };
        var hasRecoveryCopy = formats.Any(format => string.Equals(format.FormatName, ClipboardFormatNames.SparkClipboardFileData, StringComparison.OrdinalIgnoreCase));
        var canOpenLink = Uri.TryCreate(plainText, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        var source = string.IsNullOrWhiteSpace(clip.SourceAppId) ? null : await _store.GetSourceApplicationAsync(clip.SourceAppId, cancellationToken);
        var sourceCard = source is null ? null : new ClipSourceApplication(
            source.PublicId,
            source.DisplayName,
            source.Icon16FileName is null ? null : "source-icon:" + source.Icon16FileName,
            ToContractSourceAttribution(clip.SourceAttribution));
        return new ClipListItem(
            clip.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            presentation.Category,
            favoriteList ? null : clip.CreatedAt,
            favoriteList ? clip.FavoritedAt : null,
            clip.IsPinned,
            clip.IsFavorite,
            new ClipFormatSummary(new ClipPrimaryFormat(primary.FormatName), formats.Select(format => format.FormatName).ToArray(), formats.Sum(format => (long)format.Data.Length)),
            sourceCard,
            preview,
            new ClipCapabilities(true, !string.IsNullOrEmpty(plainText), files?.Entries.Any(entry => entry.Exists) == true, hasRecoveryCopy, canOpenLink, !string.IsNullOrWhiteSpace(plainText)));
    }

    private async Task<ClipListItem> GetCardAsync(long clipId, bool favoriteList, CancellationToken cancellationToken)
    {
        var clip = await _store.GetByIdAsync(clipId, cancellationToken) ?? throw new KeyNotFoundException("NOT_FOUND");
        var snapshot = await _store.LoadSnapshotAsync(clipId, cancellationToken) ?? throw new KeyNotFoundException("NOT_FOUND");
        return await MapAsync(clip, snapshot, favoriteList, cancellationToken);
    }

    private static string ToContractSourceAttribution(ClipboardSourceAttribution attribution)
        => attribution is ClipboardSourceAttribution.ClipboardOwner ? "owner" : "unknown";

    private static long ParseClipId(string id)
    {
        if (!long.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var clipId) || clipId < 1)
        {
            throw new ArgumentException("INVALID_REQUEST", nameof(id));
        }
        return clipId;
    }

    private static FileClipPreview BuildFilePreview(long clipId, IReadOnlyList<ClipboardFormatPayload> formats)
    {
        var dropFiles = formats.FirstOrDefault(format => string.Equals(format.FormatName, ClipboardFormatNames.DropFiles, StringComparison.OrdinalIgnoreCase));
        var paths = dropFiles is null ? [] : ClipDescriptionBuilder.ReadDropFiles(dropFiles.Data.Span);
        var entries = paths.Take(FilePreviewLimit).Select((path, ordinal) => new FileClipPreviewEntry(
            $"{clipId}:{ordinal}", Path.GetFileName(path), Directory.Exists(path) ? "directory" : "file", Path.GetExtension(path) is { Length: > 0 } extension ? extension : null, File.Exists(path) || Directory.Exists(path))).ToArray();
        return new FileClipPreview(paths.Count, entries.Length, paths.Count > entries.Length, entries);
    }

    private PageSnapshot? GetSnapshot(string? snapshotId, string fingerprint)
    {
        if (string.IsNullOrWhiteSpace(snapshotId)) return null;
        lock (_snapshotGate)
        {
            RemoveExpiredSnapshots();
            if (!_snapshots.TryGetValue(snapshotId, out var snapshot) || !string.Equals(snapshot.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("SNAPSHOT_EXPIRED");
            }
            return snapshot;
        }
    }

    private PageSnapshot CreateSnapshot(string fingerprint, IReadOnlyList<SnapshotRecord> records)
    {
        lock (_snapshotGate)
        {
            RemoveExpiredSnapshots();
            while (_snapshots.Count >= 32)
            {
                var oldest = _snapshots.Values.OrderBy(value => value.ExpiresAt).First();
                _snapshots.Remove(oldest.Id);
            }
            var snapshot = new PageSnapshot(Guid.NewGuid().ToString("N"), fingerprint, DateTimeOffset.UtcNow.Add(SnapshotLifetime), records);
            _snapshots.Add(snapshot.Id, snapshot);
            return snapshot;
        }
    }

    private void RemoveExpiredSnapshots()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var id in _snapshots.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToArray()) _snapshots.Remove(id);
    }

    private void InvalidateSnapshots()
    {
        lock (_snapshotGate) _snapshots.Clear();
    }

    private static string BuildFingerprint(ClipListRequest request, bool favoriteOnly)
        => string.Join('|', favoriteOnly, request.PinnedOnly, request.Keyword?.Trim() ?? string.Empty, string.Join(',', (request.Categories ?? Array.Empty<ClipboardContentKind>()).OrderBy(kind => kind)), string.Join(',', (request.SourceAppIds ?? Array.Empty<string>()).OrderBy(id => id, StringComparer.Ordinal)));

    private static string EncodeCursor(int offset)
        => Convert.ToBase64String(BitConverter.GetBytes(offset));

    private static int ParseCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return 0;
        try
        {
            var bytes = Convert.FromBase64String(cursor);
            return bytes.Length == sizeof(int) ? BitConverter.ToInt32(bytes) : -1;
        }
        catch (FormatException) { return -1; }
    }

    private sealed record SnapshotRecord(ClipboardClip Clip, ClipboardSnapshot Snapshot);
    private sealed record PageSnapshot(string Id, string Fingerprint, DateTimeOffset ExpiresAt, IReadOnlyList<SnapshotRecord> Records);
}
