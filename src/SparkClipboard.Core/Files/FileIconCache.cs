namespace SparkClipboard.Core.Files;

/// <summary>Explains which stable Shell characteristic owns a cached file icon.</summary>
public enum FileIconCacheKind
{
    Directory,
    Extension,
    Executable,
    Filename
}

/// <summary>
/// Persistent metadata for a Worker-owned file icon PNG. The PNG bytes live in the resource
/// directory; this model deliberately never contains a filesystem path visible to callers.
/// </summary>
public sealed record FileIconCacheEntry(
    FileIconCacheKind Kind,
    string CacheKey,
    string Platform,
    string IconFileName,
    string IconVersion,
    string? SourceFingerprint,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset LastAccessedAt);

/// <summary>Stable identity used to share a Shell icon cache entry without exposing a path to the UI.</summary>
public sealed record FileIconCacheIdentity(FileIconCacheKind Kind, string CacheKey);

public static class FileIconCacheKeyBuilder
{
    public const string DirectoryKey = "<directory>";
    public const string NoExtensionKey = "<no-extension>";

    public static FileIconCacheIdentity Create(string path, bool isDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (isDirectory) return new FileIconCacheIdentity(FileIconCacheKind.Directory, DirectoryKey);

        var extension = Path.GetExtension(path);
        if (string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return new FileIconCacheIdentity(FileIconCacheKind.Executable, NormalizePath(path));
        }

        if (!string.IsNullOrEmpty(extension))
        {
            return new FileIconCacheIdentity(FileIconCacheKind.Extension, extension.ToLowerInvariant());
        }

        var fileName = Path.GetFileName(path);
        return new FileIconCacheIdentity(FileIconCacheKind.Filename, string.IsNullOrWhiteSpace(fileName) ? NoExtensionKey : fileName);
    }

    private static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
}
