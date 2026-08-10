using System.Collections.Concurrent;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Files;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Background.Files;

/// <summary>Coordinates lazy file-icon lookup without allowing a list request to expose source paths.</summary>
public sealed class FileIconResolver(
    IClipboardClipStore store,
    IFileIconProvider provider,
    IFileIconResourceStore resources)
{
    private const int IconSizePx = 16;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromDays(7);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _keyGates = new(StringComparer.Ordinal);
    private long _lastCleanupUnixSeconds;

    public async Task<FileEntryIconResult> ResolveAsync(long clipId, string entryId, CancellationToken cancellationToken = default)
    {
        ScheduleCleanupIfDue();
        var ordinal = ParseEntryOrdinal(clipId, entryId);
        var snapshot = await store.LoadSnapshotAsync(clipId, cancellationToken) ?? throw new KeyNotFoundException("NOT_FOUND");
        var dropFiles = snapshot.Formats.FirstOrDefault(format => string.Equals(format.FormatName, ClipboardFormatNames.DropFiles, StringComparison.OrdinalIgnoreCase));
        if (dropFiles is null) throw new KeyNotFoundException("NOT_FOUND");
        var paths = ClipDescriptionBuilder.ReadDropFiles(dropFiles.Data.Span);
        if (ordinal >= paths.Count) throw new KeyNotFoundException("NOT_FOUND");

        var path = paths[ordinal];
        var exists = File.Exists(path) || Directory.Exists(path);
        var identity = FileIconCacheKeyBuilder.Create(path, Directory.Exists(path));
        var gate = _keyGates.GetOrAdd($"windows:{identity.Kind}:{identity.CacheKey}", static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var cached = await store.GetFileIconCacheEntryAsync(identity.Kind, identity.CacheKey, "windows", cancellationToken);
            var fingerprint = identity.Kind == FileIconCacheKind.Executable && exists ? GetExecutableFingerprint(path) : null;
            if (cached is not null && resources.Exists(cached.IconFileName) && !ShouldRefresh(cached, fingerprint, now))
            {
                return new FileEntryIconResult(entryId, exists, "file-icon:" + cached.IconVersion, cached.IconVersion);
            }

            if (!exists) return new FileEntryIconResult(entryId, false, null, null);
            var png = await Task.Run(() => provider.TryExtractPng(path, IconSizePx), cancellationToken);
            if (png is null || png.SizePx != IconSizePx) return new FileEntryIconResult(entryId, true, null, null);
            var resource = resources.Store(png.Data);
            if (resource is null) return new FileEntryIconResult(entryId, true, null, null);

            var entry = new FileIconCacheEntry(
                identity.Kind, identity.CacheKey, "windows", resource.FileName, resource.Version, fingerprint,
                cached?.CreatedAt ?? now, now, now);
            await store.UpsertFileIconCacheEntryAsync(entry, cancellationToken);
            return new FileEntryIconResult(entryId, true, resource.Key, resource.Version);
        }
        finally { gate.Release(); }
    }

    public async Task<int> CleanupExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var removed = await store.PruneExpiredSpecialFileIconCacheEntriesAsync(now.AddDays(-30), cancellationToken);
        foreach (var fileName in removed.Select(entry => entry.IconFileName).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!await store.IsFileIconResourceReferencedAsync(fileName, cancellationToken)) resources.Delete(fileName);
        }
        return removed.Count;
    }

    private void ScheduleCleanupIfDue()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var previous = Interlocked.Read(ref _lastCleanupUnixSeconds);
        if (now - previous < TimeSpan.FromDays(1).TotalSeconds || Interlocked.CompareExchange(ref _lastCleanupUnixSeconds, now, previous) != previous) return;
        _ = Task.Run(() => CleanupExpiredAsync(DateTimeOffset.UtcNow));
    }

    private static bool ShouldRefresh(FileIconCacheEntry cached, string? executableFingerprint, DateTimeOffset now)
        => cached.Kind == FileIconCacheKind.Executable
            ? !string.Equals(cached.SourceFingerprint, executableFingerprint, StringComparison.Ordinal)
            : now - cached.UpdatedAt >= RefreshInterval;

    private static string? GetExecutableFingerprint(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return $"{info.LastWriteTimeUtc.Ticks}:{info.Length}";
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static int ParseEntryOrdinal(long clipId, string entryId)
    {
        var prefix = clipId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":";
        if (!entryId.StartsWith(prefix, StringComparison.Ordinal) || !int.TryParse(entryId[prefix.Length..], out var ordinal) || ordinal < 0)
        {
            throw new ArgumentException("INVALID_REQUEST", nameof(entryId));
        }
        return ordinal;
    }
}

public sealed record FileEntryIconResult(string EntryId, bool Exists, string? IconKey, string? IconVersion);
