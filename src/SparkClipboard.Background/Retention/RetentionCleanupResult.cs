namespace SparkClipboard.Background.Retention;

public sealed record RetentionCleanupResult(
    int DeletedPayloadRecords,
    int DeletedBlobFiles,
    long FreedBlobBytes);
