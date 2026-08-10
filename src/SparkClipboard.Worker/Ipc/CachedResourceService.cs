using SparkClipboard.Core.Caching;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Worker.Ipc;

/// <summary>
/// Cache-aside decorator for Worker-owned PNG resources. Resources are immutable once written
/// (file names are content hashes), so misses fall back to the underlying file read, backfill the
/// cache, and capacity eviction is the only invalidation needed. Deletion invalidates the prefix
/// so a removed file is never served from a stale cache entry.
/// </summary>
internal sealed class CachedResourceService(
    WorkerClipboardResourceService inner,
    ICacheStore<WorkerPngResource> cache) : IClipboardCardResourceProvider, IFileIconResourceStore, IWorkerPngResourceReader
{
    public FileIconResourceReference? Store(ReadOnlyMemory<byte> pngBytes)
        => inner.Store(pngBytes);

    public bool Exists(string fileName)
        => inner.Exists(fileName);

    public bool Delete(string fileName)
    {
        var deleted = inner.Delete(fileName);
        if (deleted) cache.InvalidatePrefix("resource:");
        return deleted;
    }

    public Task<WorkerPngResource?> ReadAsync(string key, CancellationToken cancellationToken)
        => cache.GetAsync("resource:" + key, k => inner.ReadAsync(key, cancellationToken), cancellationToken);

    public ImageClipPreview DescribeImage(long clipId, ClipboardFormatPayload imageFormat)
        => inner.DescribeImage(clipId, imageFormat);
}
