using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;

namespace SparkClipboard.Core.Ports;

/// <summary>Creates safe, bounded image-card metadata without exposing image bytes to list callers.</summary>
public interface IClipboardCardResourceProvider
{
    ImageClipPreview DescribeImage(long clipId, ClipboardFormatPayload imageFormat);
}
