using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Platform.Windows.SourceApplications;

/// <summary>Extracts the Windows shell icon for an executable as the two cached PNG sizes.</summary>
public sealed partial class WindowsSourceApplicationIconProvider : ISourceApplicationIconProvider
{
    private static readonly int[] SupportedSizes = [16, 64];

    public IReadOnlyList<SourceApplicationIcon> ExtractIcons(ClipboardSourceApplication sourceApplication)
    {
        ArgumentNullException.ThrowIfNull(sourceApplication);
        if (sourceApplication.Platform is not SourceApplicationPlatform.Windows || !File.Exists(sourceApplication.Id))
        {
            return [];
        }

        var icons = new List<SourceApplicationIcon>(SupportedSizes.Length);
        foreach (var sizePx in SupportedSizes)
        {
            var icon = TryExtractIcon(sourceApplication.Id, sizePx);
            if (icon is not null)
            {
                icons.Add(icon);
            }
        }

        return icons;
    }

    private static SourceApplicationIcon? TryExtractIcon(string executablePath, int sizePx)
    {
        nint handle = 0;
        try
        {
            if (PrivateExtractIcons(executablePath, 0, sizePx, sizePx, out handle, out _, 1, 0) == 0 || handle == 0)
            {
                return null;
            }

            using var extracted = Icon.FromHandle(handle);
            using var source = extracted.ToBitmap();
            using var bitmap = new Bitmap(sizePx, sizePx, PixelFormat.Format32bppPArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(source, new Rectangle(0, 0, sizePx, sizePx));
            }

            using var output = new MemoryStream();
            bitmap.Save(output, ImageFormat.Png);
            return new SourceApplicationIcon(sizePx, output.ToArray());
        }
        catch (ExternalException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        finally
        {
            if (handle != 0)
            {
                DestroyIcon(handle);
            }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint PrivateExtractIcons(
        string fileName,
        int iconIndex,
        int iconWidth,
        int iconHeight,
        out nint iconHandle,
        out uint iconId,
        uint iconCount,
        uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint iconHandle);
}
