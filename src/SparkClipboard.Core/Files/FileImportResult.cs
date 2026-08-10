namespace SparkClipboard.Core.Files;

public sealed record FileImportResult(
    int ImportedFileCount,
    IReadOnlyList<string> SkippedPaths);
