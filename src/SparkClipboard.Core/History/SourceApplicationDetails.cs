namespace SparkClipboard.Core.History;

/// <summary>
/// Internal lookup result for mapping a clip's executable identity to UI-safe source
/// metadata. <see cref="InternalId"/> never crosses the Worker IPC boundary.
/// </summary>
public sealed record SourceApplicationDetails(
    string InternalId,
    string PublicId,
    string DisplayName,
    string? Icon16FileName,
    string? Icon64FileName);
