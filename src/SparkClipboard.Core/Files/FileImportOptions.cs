namespace SparkClipboard.Core.Files;

/// <summary>Limits for the explicit Ditto-style import of copied regular files.</summary>
public sealed record FileImportOptions
{
    public long MaximumFileBytes { get; init; } = 100L * 1024 * 1024;

    public void Validate()
    {
        if (MaximumFileBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumFileBytes));
        }
    }
}
