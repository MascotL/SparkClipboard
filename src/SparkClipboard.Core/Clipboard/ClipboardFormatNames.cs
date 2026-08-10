namespace SparkClipboard.Core.Clipboard;

public static class ClipboardFormatNames
{
    public const string Text = "CF_TEXT";
    public const string Bitmap = "CF_BITMAP";
    public const string MetafilePict = "CF_METAFILEPICT";
    public const string Sylk = "CF_SYLK";
    public const string Dif = "CF_DIF";
    public const string Tiff = "CF_TIFF";
    public const string OemText = "CF_OEMTEXT";
    public const string UnicodeText = "CF_UNICODETEXT";
    public const string RichText = "Rich Text Format";
    public const string Html = "HTML Format";
    public const string DropFiles = "CF_HDROP";
    public const string Dib = "CF_DIB";
    public const string Palette = "CF_PALETTE";
    public const string PenData = "CF_PENDATA";
    public const string Riff = "CF_RIFF";
    public const string Wave = "CF_WAVE";
    public const string EnhMetafile = "CF_ENHMETAFILE";
    public const string Locale = "CF_LOCALE";
    public const string DibV5 = "CF_DIBV5";
    public const string OwnerDisplay = "CF_OWNERDISPLAY";
    public const string DisplayText = "CF_DSPTEXT";
    public const string DisplayBitmap = "CF_DSPBITMAP";
    public const string DisplayMetafilePict = "CF_DSPMETAFILEPICT";
    public const string DisplayEnhMetafile = "CF_DSPENHMETAFILE";
    public const string Png = "PNG";
    public const string SparkClipboardFileData = "SparkClipboard File Data";

    public static readonly IReadOnlyList<string> DefaultCaptureFormats =
    [
        Text,
        RichText,
        UnicodeText,
        DropFiles,
        Dib,
        Html,
        Png
    ];
}
