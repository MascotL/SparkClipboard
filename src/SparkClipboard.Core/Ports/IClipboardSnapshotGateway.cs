using SparkClipboard.Core.Clipboard;

namespace SparkClipboard.Core.Ports;

/// <summary>Captures and restores ordered raw clipboard formats as one clipboard snapshot.</summary>
public interface IClipboardSnapshotGateway
{
    Task<ClipboardSnapshotReadResult> TryCaptureSnapshotAsync(
        ClipboardCaptureOptions options,
        CancellationToken cancellationToken = default);

    Task RestoreSnapshotAsync(
        ClipboardSnapshot snapshot,
        bool markAsSelfWrite = true,
        CancellationToken cancellationToken = default);
}
