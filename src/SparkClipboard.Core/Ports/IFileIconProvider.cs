namespace SparkClipboard.Core.Ports;

/// <summary>Platform capability for resolving a file or directory's system icon into a PNG.</summary>
public interface IFileIconProvider
{
    /// <summary>
    /// Returns a PNG at the requested pixel size, or <see langword="null"/> when the platform
    /// cannot resolve an icon. Implementations must never expose a native handle to callers.
    /// </summary>
    FileIconPng? TryExtractPng(string path, int sizePx);
}

public sealed record FileIconPng(int SizePx, ReadOnlyMemory<byte> Data);

