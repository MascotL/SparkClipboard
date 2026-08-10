namespace SparkClipboard.Core.History;

public sealed record ClipboardSourceApplication
{
    public ClipboardSourceApplication(string id, string displayName, SourceApplicationPlatform platform)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("A source application ID is required.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new ArgumentException("A source application display name is required.", nameof(displayName));
        }

        Id = id;
        DisplayName = displayName;
        Platform = platform;
    }

    public string Id { get; }

    public string DisplayName { get; }

    public SourceApplicationPlatform Platform { get; }
}

public enum SourceApplicationPlatform
{
    Windows
}
