using SparkClipboard.Core.History;

namespace SparkClipboard.Core.Ports;

public interface ISourceApplicationIconProvider
{
    IReadOnlyList<SourceApplicationIcon> ExtractIcons(ClipboardSourceApplication sourceApplication);
}
