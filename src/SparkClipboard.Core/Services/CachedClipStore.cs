using SparkClipboard.Core.Caching;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Files;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Core.Services;

/// <summary>
/// Cache-aside decorator for <see cref="IClipboardClipStore"/>. Only low-churn derived data is
/// cached (source application metadata); history, snapshots and deletion flows pass through
/// unchanged so event-driven freshness is never bypassed.
/// </summary>
public sealed class CachedClipStore : IClipboardClipStore
{
    private readonly IClipboardClipStore _inner;
    private readonly ICacheStore<SourceApplicationDetails>? _sourceAppCache;

    public CachedClipStore(IClipboardClipStore inner, ICacheStore<SourceApplicationDetails>? sourceAppCache = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _sourceAppCache = sourceAppCache;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => _inner.InitializeAsync(cancellationToken);

    public Task<ClipboardClip?> GetByCrc32Async(uint crc32, CancellationToken cancellationToken = default)
        => _inner.GetByCrc32Async(crc32, cancellationToken);

    public Task<ClipboardClip?> GetByIdAsync(long clipId, CancellationToken cancellationToken = default)
        => _inner.GetByIdAsync(clipId, cancellationToken);

    public Task<ClipboardClip> SaveAsync(ClipboardSnapshot snapshot, uint crc32, CancellationToken cancellationToken = default)
        => _inner.SaveAsync(snapshot, crc32, cancellationToken);

    public Task<ClipboardSnapshot?> LoadSnapshotAsync(long clipId, CancellationToken cancellationToken = default)
        => _inner.LoadSnapshotAsync(clipId, cancellationToken);

    public Task UpdateSnapshotAsync(long clipId, ClipboardSnapshot snapshot, uint crc32, CancellationToken cancellationToken = default)
        => _inner.UpdateSnapshotAsync(clipId, snapshot, crc32, cancellationToken);

    public Task<IReadOnlyList<ClipboardClip>> ListAsync(int take, int skip = 0, CancellationToken cancellationToken = default)
        => _inner.ListAsync(take, skip, cancellationToken);

    public Task<IReadOnlyList<ClipboardClip>> ListAsync(ClipboardClipListQuery query, CancellationToken cancellationToken = default)
        => _inner.ListAsync(query, cancellationToken);

    public Task<IReadOnlyList<SourceApplicationListItem>> ListSourceApplicationsAsync(CancellationToken cancellationToken = default)
        => _inner.ListSourceApplicationsAsync(cancellationToken);

    public Task<SourceApplicationDetails?> GetSourceApplicationAsync(string internalId, CancellationToken cancellationToken = default)
    {
        if (_sourceAppCache is null)
        {
            return _inner.GetSourceApplicationAsync(internalId, cancellationToken);
        }

        return _sourceAppCache.GetAsync(
            "source-app:" + internalId,
            k => _inner.GetSourceApplicationAsync(internalId, cancellationToken),
            cancellationToken);
    }

    public Task<string?> ResolveSourceApplicationIdAsync(string publicId, CancellationToken cancellationToken = default)
        => _inner.ResolveSourceApplicationIdAsync(publicId, cancellationToken);

    public Task<bool> SetFavoriteAsync(long clipId, bool isFavorite, CancellationToken cancellationToken = default)
        => _inner.SetFavoriteAsync(clipId, isFavorite, cancellationToken);

    public Task<bool> SetPinnedAsync(long clipId, bool isPinned, CancellationToken cancellationToken = default)
        => _inner.SetPinnedAsync(clipId, isPinned, cancellationToken);

    public Task<int> PruneAsync(int maxClips, DateTimeOffset? expireBefore = null, CancellationToken cancellationToken = default)
        => _inner.PruneAsync(maxClips, expireBefore, cancellationToken);

    public Task<bool> QueueDeletionAsync(long clipId, CancellationToken cancellationToken = default)
        => _inner.QueueDeletionAsync(clipId, cancellationToken);

    public Task<bool> HasActiveDeletionTombstoneAsync(long clipId, CancellationToken cancellationToken = default)
        => _inner.HasActiveDeletionTombstoneAsync(clipId, cancellationToken);

    public Task<int> ProcessPendingDeletionsAsync(int batchSize, CancellationToken cancellationToken = default)
        => _inner.ProcessPendingDeletionsAsync(batchSize, cancellationToken);

    public Task<FileIconCacheEntry?> GetFileIconCacheEntryAsync(FileIconCacheKind kind, string cacheKey, string platform, CancellationToken cancellationToken = default)
        => _inner.GetFileIconCacheEntryAsync(kind, cacheKey, platform, cancellationToken);

    public Task UpsertFileIconCacheEntryAsync(FileIconCacheEntry entry, CancellationToken cancellationToken = default)
        => _inner.UpsertFileIconCacheEntryAsync(entry, cancellationToken);

    public Task<IReadOnlyList<FileIconCacheEntry>> PruneExpiredSpecialFileIconCacheEntriesAsync(DateTimeOffset unusedSince, CancellationToken cancellationToken = default)
        => _inner.PruneExpiredSpecialFileIconCacheEntriesAsync(unusedSince, cancellationToken);

    public Task<bool> IsFileIconResourceReferencedAsync(string fileName, CancellationToken cancellationToken = default)
        => _inner.IsFileIconResourceReferencedAsync(fileName, cancellationToken);
}
