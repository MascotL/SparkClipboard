namespace SparkClipboard.Core.History;

/// <summary>
/// Source attribution captured synchronously with a clipboard notification.
/// The attribution describes this occurrence, not the application itself.
/// </summary>
public sealed record ClipboardSourceDetection(
    ClipboardSourceApplication? Application,
    ClipboardSourceAttribution Attribution)
{
    public static readonly ClipboardSourceDetection Unknown = new(null, ClipboardSourceAttribution.Unknown);

    public static ClipboardSourceDetection FromClipboardOwner(ClipboardSourceApplication application)
    {
        ArgumentNullException.ThrowIfNull(application);
        return new ClipboardSourceDetection(application, ClipboardSourceAttribution.ClipboardOwner);
    }
}

/// <summary>Reliability of a clipboard source association.</summary>
public enum ClipboardSourceAttribution
{
    /// <summary>No reliable clipboard owner application was available.</summary>
    Unknown,

    /// <summary>Application resolved from the Windows clipboard owner HWND.</summary>
    ClipboardOwner
}
