using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Files;
using SparkClipboard.Core.History;

namespace SparkClipboard.Core.Ports;

public interface IClipboardClipStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<ClipboardClip?> GetByCrc32Async(uint crc32, CancellationToken cancellationToken = default);

    Task<ClipboardClip?> GetByIdAsync(long clipId, CancellationToken cancellationToken = default)
        => Task.FromResult<ClipboardClip?>(null);

    Task<ClipboardClip> SaveAsync(
        ClipboardSnapshot snapshot,
        uint crc32,
        CancellationToken cancellationToken = default);

    Task<ClipboardSnapshot?> LoadSnapshotAsync(long clipId, CancellationToken cancellationToken = default);

    Task UpdateSnapshotAsync(
        long clipId,
        ClipboardSnapshot snapshot,
        uint crc32,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClipboardClip>> ListAsync(int take, int skip = 0, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClipboardClip>> ListAsync(ClipboardClipListQuery query, CancellationToken cancellationToken = default)
        => ListAsync(query.Take, query.Skip, cancellationToken);

    Task<IReadOnlyList<SourceApplicationListItem>> ListSourceApplicationsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SourceApplicationListItem>>([]);

    /// <summary>Looks up UI-safe metadata for an internal source application identity.</summary>
    Task<SourceApplicationDetails?> GetSourceApplicationAsync(string internalId, CancellationToken cancellationToken = default)
        => Task.FromResult<SourceApplicationDetails?>(null);

    /// <summary>Resolves a UI-safe public source identifier for internal rule evaluation.</summary>
    Task<string?> ResolveSourceApplicationIdAsync(string publicId, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    Task<bool> SetFavoriteAsync(long clipId, bool isFavorite, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<bool> SetPinnedAsync(long clipId, bool isPinned, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<int> PruneAsync(
        int maxClips,
        DateTimeOffset? expireBefore = null,
        CancellationToken cancellationToken = default);

    Task<bool> QueueDeletionAsync(long clipId, CancellationToken cancellationToken = default);

    /// <summary>Returns whether a recently deleted Clip still has an active idempotency tombstone.</summary>
    Task<bool> HasActiveDeletionTombstoneAsync(long clipId, CancellationToken cancellationToken = default)
        => Task.FromResult(false);

    Task<int> ProcessPendingDeletionsAsync(int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Finds Worker-owned file-type icon metadata. It never exposes the resource path.</summary>
    Task<FileIconCacheEntry?> GetFileIconCacheEntryAsync(
        FileIconCacheKind kind,
        string cacheKey,
        string platform,
        CancellationToken cancellationToken = default)
        => Task.FromResult<FileIconCacheEntry?>(null);

    /// <summary>Creates or refreshes a file-type icon cache mapping after its PNG is safely written.</summary>
    Task UpsertFileIconCacheEntryAsync(FileIconCacheEntry entry, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>Returns expired, unreferenced executable/filename mappings after removing them transactionally.</summary>
    Task<IReadOnlyList<FileIconCacheEntry>> PruneExpiredSpecialFileIconCacheEntriesAsync(
        DateTimeOffset unusedSince,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<FileIconCacheEntry>>([]);

    /// <summary>Checks whether a Worker resource PNG is still referenced by any icon cache row.</summary>
    Task<bool> IsFileIconResourceReferencedAsync(string fileName, CancellationToken cancellationToken = default)
        => Task.FromResult(false);
}
