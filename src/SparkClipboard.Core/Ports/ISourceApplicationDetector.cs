using SparkClipboard.Core.History;

namespace SparkClipboard.Core.Ports;

public interface ISourceApplicationDetector
{
    /// <summary>Captures the source for the current clipboard notification before asynchronous work begins.</summary>
    ClipboardSourceDetection DetectClipboardSource();
}
