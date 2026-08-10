using SparkClipboard.Core.Files;
using SparkClipboard.Core.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace SparkClipboard.Core.Services;

/// <summary>Materializes imported file archives when needed, then writes a Clip back to the system clipboard.</summary>
public sealed class ClipboardSnapshotRestoreService
{
    private readonly IClipboardSnapshotGateway _clipboard;
    private readonly ImportedFileContentService _files;
    private readonly ILogger<ClipboardSnapshotRestoreService> _logger;

    public ClipboardSnapshotRestoreService(
        IClipboardSnapshotGateway clipboard,
        ImportedFileContentService files,
        ILogger<ClipboardSnapshotRestoreService>? logger = null)
    {
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _logger = logger ?? NullLogger<ClipboardSnapshotRestoreService>.Instance;
    }

    public async Task<FileRestoreResult> RestoreAsync(
        long clipId,
        string recoveryRootDirectory,
        CancellationToken cancellationToken = default)
    {
        var prepared = await _files.PrepareForRestoreAsync(clipId, recoveryRootDirectory, cancellationToken);
        await _clipboard.RestoreSnapshotAsync(prepared.Snapshot, markAsSelfWrite: true, cancellationToken: cancellationToken);
        _logger.LogInformation("Restored clip {ClipId} to the system clipboard with {FormatCount} formats and {RecoveredFileCount} recovered files.", clipId, prepared.Snapshot.Formats.Count, prepared.RestoredPaths.Count);
        return prepared;
    }
}
