namespace SparkClipboard.Core.Clipboard;

/// <summary>Result of reading the clipboard, retaining self-write detection for the coordinator.</summary>
public sealed record ClipboardSnapshotReadResult(ClipboardSnapshot? Snapshot, bool IsSelfWrite)
{
    public static ClipboardSnapshotReadResult Empty { get; } = new(null, false);
}
