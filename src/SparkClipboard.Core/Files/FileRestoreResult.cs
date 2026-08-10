using SparkClipboard.Core.Clipboard;

namespace SparkClipboard.Core.Files;

public sealed record FileRestoreResult(
    ClipboardSnapshot Snapshot,
    IReadOnlyList<string> RestoredPaths);
