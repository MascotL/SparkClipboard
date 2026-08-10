using System.Drawing;
using System.Drawing.Imaging;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Worker.Ipc;

/// <summary>Worker-only resource read port used by the IPC server and the caching decorator.</summary>
internal interface IWorkerPngResourceReader
{
    Task<WorkerPngResource?> ReadAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Owns only Worker-controlled PNG resources. Keys are opaque and never contain paths.</summary>
internal sealed class WorkerClipboardResourceService(string resourceDirectory) : IClipboardCardResourceProvider, IFileIconResourceStore, IWorkerPngResourceReader
{
    private const int MaximumThumbnailBytes = 512 * 1024;
    private const int MaximumSourceApplicationIconBytes = 64 * 1024;
    private const int MaximumFileIconBytes = 64 * 1024;
    private const int MaximumThumbnailEdge = 320;
    private readonly string _thumbnailDirectory = Path.Combine(Path.GetFullPath(resourceDirectory), "thumbnails");
    private readonly string _iconDirectory = Path.Combine(Path.GetFullPath(resourceDirectory), "app-icons");
    private readonly string _fileIconDirectory = Path.Combine(Path.GetFullPath(resourceDirectory), "file-icons");

    public FileIconResourceReference? Store(ReadOnlyMemory<byte> pngBytes)
    {
        if (pngBytes.Length is 0 or > MaximumFileIconBytes || !IsPng(pngBytes.Span)) return null;
        var hash = Convert.ToHexString(SHA256.HashData(pngBytes.Span)).ToLowerInvariant();
        var fileName = hash + ".png";
        Directory.CreateDirectory(_fileIconDirectory);
        var destination = Path.Combine(_fileIconDirectory, fileName);
        if (!File.Exists(destination))
        {
            var temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temporary, pngBytes.ToArray());
                File.Move(temporary, destination, overwrite: false);
            }
            catch (IOException) when (File.Exists(destination)) { }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        return new FileIconResourceReference(fileName, hash);
    }

    public bool Exists(string fileName)
        => IsSafePngName(fileName) && File.Exists(Path.Combine(_fileIconDirectory, fileName));

    public bool Delete(string fileName)
    {
        if (!IsSafePngName(fileName)) return false;
        var path = Path.Combine(_fileIconDirectory, fileName);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public ImageClipPreview DescribeImage(long clipId, ClipboardFormatPayload imageFormat)
    {
        ArgumentNullException.ThrowIfNull(imageFormat);
        var isPng = string.Equals(imageFormat.FormatName, ClipboardFormatNames.Png, StringComparison.OrdinalIgnoreCase);
        var isDib = string.Equals(imageFormat.FormatName, ClipboardFormatNames.Dib, StringComparison.OrdinalIgnoreCase);
        var rawByteSize = (long)imageFormat.Data.Length;
        if (!isPng && !isDib)
        {
            return new ImageClipPreview(null, null, 1, 1, rawByteSize);
        }
        try
        {
            using var source = DecodeBitmap(imageFormat.Data.Span, isDib);
            if (source is null)
            {
                var dimensions = isDib ? ReadDibDimensions(imageFormat.Data.Span) : null;
                return new ImageClipPreview(null, null, dimensions?.Width ?? 1, dimensions?.Height ?? 1, rawByteSize);
            }
            var width = Math.Max(source.Width, 1);
            var height = Math.Max(source.Height, 1);
            var scale = Math.Min(1d, MaximumThumbnailEdge / (double)Math.Max(width, height));
            var targetWidth = Math.Max(1, (int)Math.Round(width * scale));
            var targetHeight = Math.Max(1, (int)Math.Round(height * scale));
            using var thumbnail = new Bitmap(targetWidth, targetHeight, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(thumbnail)) graphics.DrawImage(source, 0, 0, targetWidth, targetHeight);
            using var output = new MemoryStream();
            thumbnail.Save(output, ImageFormat.Png);
            if (output.Length > MaximumThumbnailBytes) return new ImageClipPreview(null, null, width, height, rawByteSize);
            var hash = Convert.ToHexString(SHA256.HashData(output.GetBuffer().AsSpan(0, (int)output.Length))).ToLowerInvariant();
            Directory.CreateDirectory(_thumbnailDirectory);
            var fileName = $"{clipId}-{hash}.png";
            var path = Path.Combine(_thumbnailDirectory, fileName);
            if (!File.Exists(path)) File.WriteAllBytes(path, output.ToArray());
            var key = $"thumbnail:{clipId}:{hash}";
            return new ImageClipPreview(key, hash[..16], width, height, rawByteSize);
        }
        catch (ArgumentException)
        {
            return new ImageClipPreview(null, null, 1, 1, rawByteSize);
        }
        catch (ExternalException)
        {
            return new ImageClipPreview(null, null, 1, 1, rawByteSize);
        }
    }

    public async Task<WorkerPngResource?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        var isSourceIcon = key.StartsWith("source-icon:", StringComparison.Ordinal);
        var isFileIcon = key.StartsWith("file-icon:", StringComparison.Ordinal);
        var path = ResolvePath(key);
        if (path is null || !File.Exists(path)) return null;
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
        var maximumBytes = isSourceIcon ? MaximumSourceApplicationIconBytes : isFileIcon ? MaximumFileIconBytes : MaximumThumbnailBytes;
        if (bytes.Length > maximumBytes) throw new WorkerResourceTooLargeException(maximumBytes);
        if (!IsPng(bytes)) return null;
        return new WorkerPngResource(key, Convert.ToBase64String(bytes));
    }

    private string? ResolvePath(string key)
    {
        if (key.StartsWith("source-icon:", StringComparison.Ordinal))
        {
            var name = key["source-icon:".Length..];
            return IsSafePngName(name) ? Path.Combine(_iconDirectory, name) : null;
        }

        if (key.StartsWith("file-icon:", StringComparison.Ordinal))
        {
            var hash = key["file-icon:".Length..];
            return hash.Length == 64 && hash.All(Uri.IsHexDigit) ? Path.Combine(_fileIconDirectory, hash.ToLowerInvariant() + ".png") : null;
        }

        var parts = key.Split(':');
        if (parts.Length != 3 || parts[0] != "thumbnail" || !long.TryParse(parts[1], out var clipId) || clipId < 1 || parts[2].Length != 64 || !parts[2].All(Uri.IsHexDigit)) return null;
        return Path.Combine(_thumbnailDirectory, $"{clipId}-{parts[2].ToLowerInvariant()}.png");
    }

    private static bool IsSafePngName(string name)
        => name.Length == 68 && name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && name[..64].All(Uri.IsHexDigit);

    private static bool IsPng(ReadOnlySpan<byte> data)
        => data.Length >= 8 && data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

    /// <summary>GDI+ decodes BMP files but not bare CF_DIB payloads, so reconstruct the small file header.</summary>
    private static Bitmap? DecodeBitmap(ReadOnlySpan<byte> data, bool isDib)
    {
        try
        {
            var fileBytes = isDib ? CreateBmpFile(data) : data.ToArray();
            if (fileBytes is null) return null;
            using var input = new MemoryStream(fileBytes, writable: false);
            using var decoded = new Bitmap(input);
            return new Bitmap(decoded);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    private static byte[]? CreateBmpFile(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 12) return null;
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib[..4]);
        if (headerSize != 12 && (headerSize < 40 || dib.Length < headerSize)) return null;

        var bitsPerPixel = BinaryPrimitives.ReadUInt16LittleEndian(dib.Slice(headerSize == 12 ? 10 : 14, 2));
        var colorTableBytes = 0;
        var maskBytes = 0;
        if (headerSize == 12)
        {
            colorTableBytes = bitsPerPixel <= 8 ? (1 << bitsPerPixel) * 3 : 0;
        }
        else
        {
            var compression = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(16, 4));
            var colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(32, 4));
            colorTableBytes = bitsPerPixel <= 8 ? Math.Max(0, colorsUsed == 0 ? 1 << bitsPerPixel : colorsUsed) * 4 : 0;
            maskBytes = headerSize == 40 && compression is 3 or 6 ? compression == 6 ? 16 : 12 : 0;
        }
        var pixelOffset = checked(14 + headerSize + maskBytes + colorTableBytes);
        if (pixelOffset > dib.Length + 14) return null;

        var bmp = new byte[checked(dib.Length + 14)];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), pixelOffset);
        dib.CopyTo(bmp.AsSpan(14));
        return bmp;
    }

    private static (int Width, int Height)? ReadDibDimensions(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12) return null;
        var headerSize = BitConverter.ToInt32(data[..4]);
        if (headerSize == 12 && data.Length >= 8)
        {
            var width = BitConverter.ToUInt16(data.Slice(4, 2));
            var height = BitConverter.ToUInt16(data.Slice(6, 2));
            return width > 0 && height > 0 ? (width, height) : null;
        }
        if (headerSize < 40 || data.Length < 12) return null;
        var bitmapWidth = Math.Abs(BitConverter.ToInt32(data.Slice(4, 4)));
        var bitmapHeight = Math.Abs(BitConverter.ToInt32(data.Slice(8, 4)));
        return bitmapWidth > 0 && bitmapHeight > 0 ? (bitmapWidth, bitmapHeight) : null;
    }
}

internal sealed record WorkerPngResource(string Key, string DataBase64)
{
    public string MimeType => "image/png";
}

internal sealed class WorkerResourceTooLargeException(int maximumBytes) : Exception($"The requested resource exceeds the {maximumBytes}-byte communication limit.");
