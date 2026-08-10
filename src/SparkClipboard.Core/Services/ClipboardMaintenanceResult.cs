namespace SparkClipboard.Core.Services;

public sealed record ClipboardMaintenanceResult(int QueuedClipDeletions, int DeletedClipPayloadSets);
