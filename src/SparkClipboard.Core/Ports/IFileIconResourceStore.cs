namespace SparkClipboard.Core.Ports;

/// <summary>Worker-owned PNG file store for file type icons. It never accepts or returns source file paths.</summary>
public interface IFileIconResourceStore
{
    FileIconResourceReference? Store(ReadOnlyMemory<byte> pngBytes);
    bool Exists(string fileName);
    bool Delete(string fileName);
}

public sealed record FileIconResourceReference(string FileName, string Version)
{
    public string Key => "file-icon:" + Version;
}

