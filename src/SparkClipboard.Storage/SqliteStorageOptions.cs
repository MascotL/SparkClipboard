namespace SparkClipboard.Storage;

public sealed record SqliteStorageOptions
{
    public required string DatabasePath { get; init; }

    /// <summary>Directory that owns source-application image resources.</summary>
    public string? ResourceDirectory { get; init; }

    public TimeSpan BusyTimeout { get; init; } = TimeSpan.FromSeconds(5);
}
