using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Core.Services;

public sealed class ClipboardClipService
{
    private readonly IClipboardClipStore _store;

    public ClipboardClipService(IClipboardClipStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => _store.InitializeAsync(cancellationToken);

    public async Task<ClipboardClip> CaptureAsync(
        ClipboardSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var crc32 = Crc32ClipFingerprint.Compute(snapshot);
        return await CaptureAsync(snapshot, crc32, cancellationToken);
    }

    /// <summary>Stores a snapshot using a CRC already computed by a capture-stage policy.</summary>
    public Task<ClipboardClip> CaptureAsync(ClipboardSnapshot snapshot, uint crc32, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return _store.SaveAsync(snapshot, crc32, cancellationToken);
    }

    public Task<ClipboardSnapshot?> LoadSnapshotAsync(long clipId, CancellationToken cancellationToken = default)
        => _store.LoadSnapshotAsync(clipId, cancellationToken);

    public Task UpdateSnapshotAsync(long clipId, ClipboardSnapshot snapshot, CancellationToken cancellationToken = default)
        => _store.UpdateSnapshotAsync(clipId, snapshot, Crc32ClipFingerprint.Compute(snapshot), cancellationToken);

    public Task<IReadOnlyList<ClipboardClip>> ListAsync(int take, int skip = 0, CancellationToken cancellationToken = default)
        => _store.ListAsync(take, skip, cancellationToken);

    public Task<IReadOnlyList<ClipboardClip>> ListAsync(ClipboardClipListQuery query, CancellationToken cancellationToken = default)
        => _store.ListAsync(query, cancellationToken);

    public Task<bool> DeleteAsync(long clipId, CancellationToken cancellationToken = default)
        => _store.QueueDeletionAsync(clipId, cancellationToken);

    public Task<bool> SetFavoriteAsync(long clipId, bool isFavorite, CancellationToken cancellationToken = default)
        => _store.SetFavoriteAsync(clipId, isFavorite, cancellationToken);

    public Task<bool> SetPinnedAsync(long clipId, bool isPinned, CancellationToken cancellationToken = default)
        => _store.SetPinnedAsync(clipId, isPinned, cancellationToken);
}
