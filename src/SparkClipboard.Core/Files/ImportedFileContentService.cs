using System.Security.Cryptography;
using System.Text;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace SparkClipboard.Core.Files;

/// <summary>
/// Explicitly archives regular files referenced by CF_HDROP and materializes them before paste.
/// Directory trees are intentionally not imported, matching Ditto's file-content import behavior.
/// </summary>
public sealed class ImportedFileContentService(ClipboardClipService clips, ILogger<ImportedFileContentService>? logger = null)
{
    private readonly ILogger<ImportedFileContentService> _logger = logger ?? NullLogger<ImportedFileContentService>.Instance;
    public async Task<FileImportResult> ImportAsync(
        long clipId,
        FileImportOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        var snapshot = await clips.LoadSnapshotAsync(clipId, cancellationToken)
            ?? throw new InvalidOperationException($"Clip {clipId} was not found.");
        var dropFiles = snapshot.Formats.FirstOrDefault(format =>
            string.Equals(format.FormatName, ClipboardFormatNames.DropFiles, StringComparison.Ordinal));
        if (dropFiles is null)
        {
            return new FileImportResult(0, []);
        }

        var additions = new List<ClipboardFormatPayload>();
        var skipped = new List<string>();
        foreach (var path in ClipDescriptionBuilder.ReadDropFiles(dropFiles.Data.Span))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > options.MaximumFileBytes)
                {
                    skipped.Add(path);
                    continue;
                }

                var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
                if (bytes.LongLength > options.MaximumFileBytes)
                {
                    skipped.Add(path);
                    continue;
                }

                additions.Add(new ClipboardFormatPayload(
                    snapshot.Formats.Count + additions.Count,
                    ClipboardFormatNames.SparkClipboardFileData,
                    Encode(path, bytes)));
            }
            catch (IOException)
            {
                skipped.Add(path);
            }
            catch (UnauthorizedAccessException)
            {
                skipped.Add(path);
            }
        }

        if (additions.Count > 0)
        {
            var updated = new ClipboardSnapshot(snapshot.Formats.Concat(additions).ToArray(), snapshot.CapturedAt);
            await clips.UpdateSnapshotAsync(clipId, updated, cancellationToken);
        }

        _logger.LogInformation("Imported {ImportedCount} copied files and skipped {SkippedCount} entries for clip {ClipId}.", additions.Count, skipped.Count, clipId);

        return new FileImportResult(additions.Count, skipped);
    }

    public async Task<FileRestoreResult> PrepareForRestoreAsync(
        long clipId,
        string recoveryRootDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recoveryRootDirectory);
        var snapshot = await clips.LoadSnapshotAsync(clipId, cancellationToken)
            ?? throw new InvalidOperationException($"Clip {clipId} was not found.");
        var archives = snapshot.Formats
            .Where(format => string.Equals(format.FormatName, ClipboardFormatNames.SparkClipboardFileData, StringComparison.Ordinal))
            .ToArray();
        if (archives.Length == 0)
        {
            return new FileRestoreResult(snapshot, []);
        }

        var root = Path.GetFullPath(recoveryRootDirectory);
        var clipDirectory = Path.Combine(root, clipId.ToString(System.Globalization.CultureInfo.InvariantCulture), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(clipDirectory);
        var restored = new List<string>();
        foreach (var archive in archives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryDecode(archive.Data.Span, out var originalPath, out var expectedMd5, out var bytes))
            {
                continue;
            }

            var actualMd5 = Convert.ToHexString(MD5.HashData(bytes));
            if (!string.Equals(expectedMd5, actualMd5, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = AllocateTargetPath(clipDirectory, Path.GetFileName(originalPath));
            if (!target.StartsWith(clipDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            await File.WriteAllBytesAsync(target, bytes, cancellationToken);
            if (string.Equals(Convert.ToHexString(MD5.HashData(await File.ReadAllBytesAsync(target, cancellationToken))), expectedMd5, StringComparison.OrdinalIgnoreCase))
            {
                restored.Add(target);
            }
        }

        var output = new List<ClipboardFormatPayload>();
        var replacedDropFiles = false;
        foreach (var format in snapshot.Formats)
        {
            if (string.Equals(format.FormatName, ClipboardFormatNames.SparkClipboardFileData, StringComparison.Ordinal))
            {
                continue;
            }

            if (restored.Count > 0 && string.Equals(format.FormatName, ClipboardFormatNames.DropFiles, StringComparison.Ordinal) && !replacedDropFiles)
            {
                output.Add(new ClipboardFormatPayload(output.Count, ClipboardFormatNames.DropFiles, ClipDescriptionBuilder.BuildDropFiles(restored)));
                replacedDropFiles = true;
                continue;
            }

            output.Add(new ClipboardFormatPayload(output.Count, format.FormatName, format.Data));
        }

        _logger.LogInformation("Restored {RestoredCount} archived files for clip {ClipId}.", restored.Count, clipId);
        return new FileRestoreResult(new ClipboardSnapshot(output, snapshot.CapturedAt), restored);
    }

    private static byte[] Encode(string originalPath, byte[] bytes)
    {
        var path = Encoding.UTF8.GetBytes(originalPath);
        var md5 = Encoding.ASCII.GetBytes(Convert.ToHexString(MD5.HashData(bytes)));
        var result = new byte[path.Length + 1 + md5.Length + 1 + bytes.Length];
        path.CopyTo(result, 0);
        md5.CopyTo(result, path.Length + 1);
        bytes.CopyTo(result, path.Length + 1 + md5.Length + 1);
        return result;
    }

    private static bool TryDecode(ReadOnlySpan<byte> data, out string originalPath, out string md5, out byte[] bytes)
    {
        originalPath = string.Empty;
        md5 = string.Empty;
        bytes = [];
        var firstNull = data.IndexOf((byte)0);
        if (firstNull <= 0)
        {
            return false;
        }

        var remaining = data[(firstNull + 1)..];
        var secondNull = remaining.IndexOf((byte)0);
        if (secondNull != 32)
        {
            return false;
        }

        originalPath = Encoding.UTF8.GetString(data[..firstNull]);
        md5 = Encoding.ASCII.GetString(remaining[..secondNull]);
        bytes = remaining[(secondNull + 1)..].ToArray();
        return Path.GetFileName(originalPath).Length > 0;
    }

    private static string AllocateTargetPath(string directory, string fileName)
    {
        var safeName = string.IsNullOrWhiteSpace(fileName) ? "recovered-file" : fileName;
        var candidate = Path.GetFullPath(Path.Combine(directory, safeName));
        var stem = Path.GetFileNameWithoutExtension(safeName);
        var extension = Path.GetExtension(safeName);
        for (var index = 1; File.Exists(candidate); index++)
        {
            candidate = Path.GetFullPath(Path.Combine(directory, $"{stem} ({index}){extension}"));
        }

        return candidate;
    }
}
