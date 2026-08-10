using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Platform.Windows.Files;

/// <summary>
/// Resolves a Windows Shell file-type icon. SHGetFileInfo honours Explorer's current association,
/// so a .txt file receives its configured editor icon rather than a frontend-defined glyph.
/// </summary>
public sealed partial class WindowsShellFileIconProvider : IFileIconProvider
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiSmallIcon = 0x000000001;

    public FileIconPng? TryExtractPng(string path, int sizePx)
    {
        if (string.IsNullOrWhiteSpace(path) || sizePx != 16 || (!File.Exists(path) && !Directory.Exists(path))) return null;

        nint iconHandle = 0;
        try
        {
            var result = SHGetFileInfo(path, 0, out var info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiSmallIcon);
            if (result == 0 || info.IconHandle == 0) return null;
            iconHandle = info.IconHandle;

            // The small Shell icon is normally 16px. Rasterize into an exact-size PNG so the
            // resource cache has one deterministic representation and no HICON crosses layers.
            using var icon = Icon.FromHandle(iconHandle);
            using var source = icon.ToBitmap();
            using var target = new Bitmap(sizePx, sizePx, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(target))
            {
                graphics.Clear(Color.Transparent);
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(source, new Rectangle(0, 0, sizePx, sizePx));
            }
            using var output = new MemoryStream();
            target.Save(output, ImageFormat.Png);
            return new FileIconPng(sizePx, output.ToArray());
        }
        catch (ArgumentException) { return null; }
        catch (ExternalException) { return null; }
        finally
        {
            if (iconHandle != 0) DestroyIcon(iconHandle);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SHGetFileInfo(
        string path,
        uint fileAttributes,
        out ShFileInfo fileInfo,
        uint cbFileInfo,
        uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public nint IconHandle;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint iconHandle);
}
