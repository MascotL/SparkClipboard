namespace SparkClipboard.Background.Retention;

public sealed record RetentionOptions
{
    public long MaxBlobBytes { get; init; } = 512L * 1024 * 1024;

    public bool DeleteExpiredPayloads { get; init; } = true;

    public bool DeleteOrphanBlobs { get; init; } = true;
}
