using SparkClipboard.Core.Clipboard;

namespace SparkClipboard.Core.History;

/// <summary>Mutually exclusive primary presentation kind for history cards.</summary>
public enum ClipboardContentKind
{
    Text,
    Image,
    File
}

public static class ClipboardContentKindClassifier
{
    public static ClipboardContentKind Classify(IReadOnlyList<ClipboardFormatPayload> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);

        if (Contains(formats, ClipboardFormatNames.DropFiles) || Contains(formats, ClipboardFormatNames.SparkClipboardFileData))
        {
            return ClipboardContentKind.File;
        }

        if (Contains(formats, ClipboardFormatNames.Png) || Contains(formats, ClipboardFormatNames.Dib))
        {
            return ClipboardContentKind.Image;
        }

        return ClipboardContentKind.Text;
    }

    private static bool Contains(IReadOnlyList<ClipboardFormatPayload> formats, string formatName)
        => formats.Any(format => string.Equals(format.FormatName, formatName, StringComparison.OrdinalIgnoreCase));
}
