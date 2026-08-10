namespace SparkClipboard.Core.History;

/// <summary>A rasterized source-application icon ready for on-disk PNG caching.</summary>
public sealed record SourceApplicationIcon
{
    public SourceApplicationIcon(int sizePx, ReadOnlyMemory<byte> pngBytes)
    {
        if (sizePx is not 16 and not 64)
        {
            throw new ArgumentOutOfRangeException(nameof(sizePx), "Only 16px and 64px source icons are supported.");
        }

        if (pngBytes.IsEmpty)
        {
            throw new ArgumentException("PNG bytes are required.", nameof(pngBytes));
        }

        SizePx = sizePx;
        PngBytes = pngBytes.ToArray();
    }

    public int SizePx { get; }

    public ReadOnlyMemory<byte> PngBytes { get; }
}
