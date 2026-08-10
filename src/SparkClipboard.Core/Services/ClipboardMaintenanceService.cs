using SparkClipboard.Core.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace SparkClipboard.Core.Services;

/// <summary>Runs bounded Clip retention and delayed format-data deletion.</summary>
public sealed class ClipboardMaintenanceService(IClipboardClipStore store, ILogger<ClipboardMaintenanceService>? logger = null)
{
    private readonly ILogger<ClipboardMaintenanceService> _logger = logger ?? NullLogger<ClipboardMaintenanceService>.Instance;
    public async Task<ClipboardMaintenanceResult> CleanupAsync(
        int maximumClips,
        DateTimeOffset? expireBefore = null,
        int deleteBatchSize = 100,
        CancellationToken cancellationToken = default)
    {
        if (deleteBatchSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(deleteBatchSize));
        }

        var queued = await store.PruneAsync(maximumClips, expireBefore, cancellationToken);
        var deleted = await store.ProcessPendingDeletionsAsync(deleteBatchSize, cancellationToken);
        _logger.LogInformation("Clip maintenance queued {QueuedCount} deletions and removed {DeletedCount} format sets.", queued, deleted);
        return new ClipboardMaintenanceResult(queued, deleted);
    }
}
