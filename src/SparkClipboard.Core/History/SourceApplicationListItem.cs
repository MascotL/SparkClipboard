namespace SparkClipboard.Core.History;

public sealed record SourceApplicationListItem(
    string PublicId,
    string DisplayName,
    string? Icon16FileName,
    string? Icon64FileName);
