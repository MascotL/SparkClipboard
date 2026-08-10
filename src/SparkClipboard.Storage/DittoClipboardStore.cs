using Microsoft.Data.Sqlite;
using System.Data.Common;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Files;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Security.Cryptography;
using System.Text;

namespace SparkClipboard.Storage;

public sealed class DittoClipboardStore : IClipboardClipStore
{
    private static readonly TimeSpan DeletionTombstoneLifetime = TimeSpan.FromDays(7);
    private const int MaximumSourceApplicationIconBytes = 64 * 1024;
    private readonly string _connectionString;
    private readonly TimeSpan _busyTimeout;
    private readonly string _iconDirectory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogger<DittoClipboardStore> _logger;

    public DittoClipboardStore(SqliteStorageOptions options, ILogger<DittoClipboardStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            throw new ArgumentException("Database path is required.", nameof(options));
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath));
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var resourceDirectory = options.ResourceDirectory ?? Path.Combine(directory!, "resources");
        _iconDirectory = Path.Combine(Path.GetFullPath(resourceDirectory), "app-icons");
        Directory.CreateDirectory(_iconDirectory);

        _busyTimeout = options.BusyTimeout;
        _logger = logger ?? NullLogger<DittoClipboardStore>.Instance;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = options.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Initializing Ditto Clip database.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA busy_timeout = {(long)_busyTimeout.TotalMilliseconds};";
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = "PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON; PRAGMA auto_vacuum = INCREMENTAL;";
            await command.ExecuteNonQueryAsync(cancellationToken);

            // User approved deleting development-only history that cannot be migrated losslessly.
            command.CommandText = "DROP TABLE IF EXISTS clipboard_payloads; DROP TABLE IF EXISTS clipboard_items; DROP TABLE IF EXISTS schema_migrations;";
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = SchemaSql;
            await command.ExecuteNonQueryAsync(cancellationToken);
            await EnsureSourceColumnAsync(connection, cancellationToken);
            await EnsureSourceAttributionColumnAsync(connection, cancellationToken);
            await EnsureFavoriteColumnAsync(connection, cancellationToken);
            await EnsureCardMetadataColumnsAsync(connection, cancellationToken);
            await EnsureSearchSchemaAsync(connection, cancellationToken);
            await EnsureFileIconCacheSchemaAsync(connection, cancellationToken);
            await PruneExpiredDeletionTombstonesAsync(connection, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ClipboardClip?> GetByCrc32Async(uint crc32, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = SelectClipSql + " WHERE crc32 = $crc32 LIMIT 1;";
            command.Parameters.AddWithValue("$crc32", unchecked((long)crc32));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadClip(reader) : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ClipboardClip?> GetByIdAsync(long clipId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = SelectClipSql + " WHERE id = $id LIMIT 1;";
            command.Parameters.AddWithValue("$id", clipId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadClip(reader) : null;
        }
        finally { _gate.Release(); }
    }

    public async Task<FileIconCacheEntry?> GetFileIconCacheEntryAsync(
        FileIconCacheKind kind,
        string cacheKey,
        string platform,
        CancellationToken cancellationToken = default)
    {
        ValidateFileIconCacheIdentity(kind, cacheKey, platform);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT icon_file_name, icon_version, source_fingerprint, created_at, updated_at, last_accessed_at
                FROM file_icon_cache
                WHERE cache_kind = $kind AND cache_key = $key AND platform = $platform
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$kind", ToDatabaseFileIconCacheKind(kind));
            command.Parameters.AddWithValue("$key", cacheKey);
            command.Parameters.AddWithValue("$platform", platform);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) return null;

            var now = DateTimeOffset.UtcNow;
            var entry = new FileIconCacheEntry(
                kind,
                cacheKey,
                platform,
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(3)),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4)),
                now);

            await using var touch = connection.CreateCommand();
            touch.CommandText = """
                UPDATE file_icon_cache SET last_accessed_at = $last_accessed_at
                WHERE cache_kind = $kind AND cache_key = $key AND platform = $platform;
                """;
            touch.Parameters.AddWithValue("$last_accessed_at", now.ToUnixTimeSeconds());
            touch.Parameters.AddWithValue("$kind", ToDatabaseFileIconCacheKind(kind));
            touch.Parameters.AddWithValue("$key", cacheKey);
            touch.Parameters.AddWithValue("$platform", platform);
            await touch.ExecuteNonQueryAsync(cancellationToken);
            return entry;
        }
        finally { _gate.Release(); }
    }

    public async Task UpsertFileIconCacheEntryAsync(FileIconCacheEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ValidateFileIconCacheIdentity(entry.Kind, entry.CacheKey, entry.Platform);
        if (!IsSafePngFileName(entry.IconFileName)) throw new ArgumentException("Icon file name must be a SHA-256 PNG file name.", nameof(entry));
        if (entry.IconVersion.Length != 64 || !entry.IconVersion.All(Uri.IsHexDigit)) throw new ArgumentException("Icon version must be a SHA-256 hex string.", nameof(entry));

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO file_icon_cache(cache_kind, cache_key, platform, icon_file_name, icon_version, source_fingerprint, created_at, updated_at, last_accessed_at)
                VALUES($kind, $key, $platform, $file_name, $version, $source_fingerprint, $created_at, $updated_at, $last_accessed_at)
                ON CONFLICT(cache_kind, cache_key, platform) DO UPDATE SET
                    icon_file_name = excluded.icon_file_name,
                    icon_version = excluded.icon_version,
                    source_fingerprint = excluded.source_fingerprint,
                    updated_at = excluded.updated_at,
                    last_accessed_at = excluded.last_accessed_at;
                """;
            command.Parameters.AddWithValue("$kind", ToDatabaseFileIconCacheKind(entry.Kind));
            command.Parameters.AddWithValue("$key", entry.CacheKey);
            command.Parameters.AddWithValue("$platform", entry.Platform);
            command.Parameters.AddWithValue("$file_name", entry.IconFileName);
            command.Parameters.AddWithValue("$version", entry.IconVersion.ToLowerInvariant());
            command.Parameters.AddWithValue("$source_fingerprint", (object?)entry.SourceFingerprint ?? DBNull.Value);
            command.Parameters.AddWithValue("$created_at", entry.CreatedAt.ToUnixTimeSeconds());
            command.Parameters.AddWithValue("$updated_at", entry.UpdatedAt.ToUnixTimeSeconds());
            command.Parameters.AddWithValue("$last_accessed_at", entry.LastAccessedAt.ToUnixTimeSeconds());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<FileIconCacheEntry>> PruneExpiredSpecialFileIconCacheEntriesAsync(DateTimeOffset unusedSince, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var expired = new List<FileIconCacheEntry>();
            await using (var select = connection.CreateCommand())
            {
                select.Transaction = (SqliteTransaction)transaction;
                select.CommandText = """
                    SELECT cache_kind, cache_key, platform, icon_file_name, icon_version, source_fingerprint, created_at, updated_at, last_accessed_at
                    FROM file_icon_cache cache
                    WHERE cache.cache_kind IN ('executable', 'filename')
                      AND cache.last_accessed_at < $unused_since
                      AND NOT EXISTS (
                          SELECT 1 FROM clip_file_icon_index reference
                          INNER JOIN clips clip ON clip.id = reference.clip_id
                          WHERE reference.cache_kind = cache.cache_kind AND reference.cache_key = cache.cache_key
                      );
                    """;
                select.Parameters.AddWithValue("$unused_since", unusedSince.ToUnixTimeSeconds());
                await using var reader = await select.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    expired.Add(new FileIconCacheEntry(
                        FromDatabaseFileIconCacheKind(reader.GetString(0)), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                        reader.IsDBNull(5) ? null : reader.GetString(5), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(6)), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(7)), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(8))));
                }
            }
            foreach (var entry in expired)
            {
                await using var delete = connection.CreateCommand();
                delete.Transaction = (SqliteTransaction)transaction;
                delete.CommandText = "DELETE FROM file_icon_cache WHERE cache_kind = $kind AND cache_key = $key AND platform = $platform;";
                delete.Parameters.AddWithValue("$kind", ToDatabaseFileIconCacheKind(entry.Kind));
                delete.Parameters.AddWithValue("$key", entry.CacheKey);
                delete.Parameters.AddWithValue("$platform", entry.Platform);
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            return expired;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> IsFileIconResourceReferencedAsync(string fileName, CancellationToken cancellationToken = default)
    {
        if (!IsSafePngFileName(fileName)) throw new ArgumentException("Icon file name must be a SHA-256 PNG file name.", nameof(fileName));
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT EXISTS(SELECT 1 FROM file_icon_cache WHERE icon_file_name = $file_name);";
            command.Parameters.AddWithValue("$file_name", fileName);
            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0;
        }
        finally { _gate.Release(); }
    }

    public async Task<ClipboardClip> SaveAsync(
        ClipboardSnapshot snapshot,
        uint crc32,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _logger.LogDebug("Saving Clip with {FormatCount} formats and {TotalBytes} bytes.", snapshot.Formats.Count, snapshot.Formats.Sum(format => format.Data.Length));
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var now = snapshot.CapturedAt.ToUnixTimeSeconds();
            var sourceAppId = await UpsertSourceApplicationAsync(connection, transaction, snapshot.SourceApplication, cancellationToken);
            if (sourceAppId is not null && snapshot.SourceApplicationIcons.Count > 0)
            {
                try
                {
                    await CacheSourceApplicationIconsAsync(connection, transaction, sourceAppId, snapshot.SourceApplicationIcons, cancellationToken);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                {
                    _logger.LogWarning(ex, "Could not cache icons for source application {SourceApplication}.", snapshot.SourceApplication!.DisplayName);
                }
            }
            var existing = await GetByCrc32WithinTransactionAsync(connection, transaction, crc32, cancellationToken);
            if (existing is not null)
            {
                var order = await NextOrderAsync(connection, transaction, cancellationToken);
                await using var update = connection.CreateCommand();
                update.Transaction = (SqliteTransaction)transaction;
                update.CommandText = """
                    UPDATE clips
                    SET clip_order = $order,
                        last_paste_at = $last_paste_at,
                        source_app_id = COALESCE($source_app_id, source_app_id),
                        source_attribution = CASE WHEN $source_app_id IS NULL THEN source_attribution ELSE $source_attribution END
                    WHERE id = $id;
                    """;
                update.Parameters.AddWithValue("$order", order);
                update.Parameters.AddWithValue("$last_paste_at", now);
                update.Parameters.AddWithValue("$id", existing.Id);
                update.Parameters.AddWithValue("$source_app_id", (object?)sourceAppId ?? DBNull.Value);
                update.Parameters.AddWithValue("$source_attribution", ToDatabaseSourceAttribution(snapshot.SourceAttribution));
                await update.ExecuteNonQueryAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return existing with
                {
                    ClipOrder = order,
                    LastPasteAt = snapshot.CapturedAt,
                    SourceAppId = sourceAppId ?? existing.SourceAppId,
                    SourceAttribution = sourceAppId is null ? existing.SourceAttribution : snapshot.SourceAttribution
                };
            }

            var clipOrder = await NextOrderAsync(connection, transaction, cancellationToken);
            await using var insertClip = connection.CreateCommand();
            insertClip.Transaction = (SqliteTransaction)transaction;
            insertClip.CommandText = """
                INSERT INTO clips (
                    created_at, description, shortcut, dont_auto_delete, crc32, is_group, parent_id,
                    quick_paste_text, clip_order, clip_group_order, global_shortcut, last_paste_at,
                    sticky_clip_order, sticky_clip_group_order, move_to_group_shortcut, global_move_to_group_shortcut, source_app_id, source_attribution, search_text, content_kind, preview_is_truncated)
                VALUES (
                    $created_at, $description, 0, 0, $crc32, 0, -1,
                    NULL, $clip_order, $clip_group_order, 0, $last_paste_at,
                    $sticky_clip_order, $sticky_clip_group_order, 0, 0, $source_app_id, $source_attribution, $search_text, $content_kind, $preview_is_truncated);
                SELECT last_insert_rowid();
                """;
            insertClip.Parameters.AddWithValue("$created_at", now);
            insertClip.Parameters.AddWithValue("$description", snapshot.Description);
            insertClip.Parameters.AddWithValue("$crc32", unchecked((long)crc32));
            insertClip.Parameters.AddWithValue("$clip_order", clipOrder);
            insertClip.Parameters.AddWithValue("$clip_group_order", clipOrder);
            insertClip.Parameters.AddWithValue("$last_paste_at", now);
            insertClip.Parameters.AddWithValue("$sticky_clip_order", ClipboardClip.NotSticky);
            insertClip.Parameters.AddWithValue("$sticky_clip_group_order", ClipboardClip.NotSticky);
            insertClip.Parameters.AddWithValue("$source_app_id", (object?)sourceAppId ?? DBNull.Value);
            insertClip.Parameters.AddWithValue("$source_attribution", ToDatabaseSourceAttribution(snapshot.SourceAttribution));
            insertClip.Parameters.AddWithValue("$search_text", (object?)snapshot.SearchText ?? DBNull.Value);
            insertClip.Parameters.AddWithValue("$content_kind", ToDatabaseContentKind(snapshot.ContentKind));
            insertClip.Parameters.AddWithValue("$preview_is_truncated", snapshot.IsPreviewTruncated ? 1 : 0);
            var clipId = Convert.ToInt64(await insertClip.ExecuteScalarAsync(cancellationToken));

            foreach (var format in snapshot.Formats)
            {
                await using var insertFormat = connection.CreateCommand();
                insertFormat.Transaction = (SqliteTransaction)transaction;
                insertFormat.CommandText = "INSERT INTO clip_formats (clip_id, ordinal, format_name, data) VALUES ($clip_id, $ordinal, $format_name, $data);";
                insertFormat.Parameters.AddWithValue("$clip_id", clipId);
                insertFormat.Parameters.AddWithValue("$ordinal", format.Ordinal);
                insertFormat.Parameters.AddWithValue("$format_name", format.FormatName);
                insertFormat.Parameters.Add("$data", SqliteType.Blob).Value = format.Data.ToArray();
                await insertFormat.ExecuteNonQueryAsync(cancellationToken);
            }

            await IndexSpecialFileIconsAsync(connection, transaction, clipId, snapshot.Formats, cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return new ClipboardClip
            {
                Id = clipId,
                CreatedAt = snapshot.CapturedAt,
                Description = snapshot.Description,
                Crc32 = crc32,
                SourceAppId = sourceAppId,
                SourceAttribution = snapshot.SourceAttribution,
                ContentKind = snapshot.ContentKind,
                IsPreviewTruncated = snapshot.IsPreviewTruncated,
                ClipOrder = clipOrder,
                ClipGroupOrder = clipOrder,
                LastPasteAt = snapshot.CapturedAt
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ClipboardSnapshot?> LoadSnapshotAsync(long clipId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var header = connection.CreateCommand();
            header.CommandText = "SELECT created_at FROM clips WHERE id = $id LIMIT 1;";
            header.Parameters.AddWithValue("$id", clipId);
            var createdAt = await header.ExecuteScalarAsync(cancellationToken);
            if (createdAt is null || createdAt is DBNull)
            {
                return null;
            }

            await using var formats = connection.CreateCommand();
            formats.CommandText = "SELECT ordinal, format_name, data FROM clip_formats WHERE clip_id = $clip_id ORDER BY ordinal ASC;";
            formats.Parameters.AddWithValue("$clip_id", clipId);
            var values = new List<ClipboardFormatPayload>();
            await using var reader = await formats.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                values.Add(new ClipboardFormatPayload(reader.GetInt32(0), reader.GetString(1), (byte[])reader[2]));
            }

            return values.Count == 0
                ? null
                : new ClipboardSnapshot(values, DateTimeOffset.FromUnixTimeSeconds(Convert.ToInt64(createdAt)));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpdateSnapshotAsync(
        long clipId,
        ClipboardSnapshot snapshot,
        uint crc32,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var update = connection.CreateCommand())
            {
                update.Transaction = (SqliteTransaction)transaction;
                update.CommandText = "UPDATE clips SET description = $description, search_text = $search_text, content_kind = $content_kind, preview_is_truncated = $preview_is_truncated, crc32 = $crc32 WHERE id = $id;";
                update.Parameters.AddWithValue("$description", snapshot.Description);
                update.Parameters.AddWithValue("$search_text", (object?)snapshot.SearchText ?? DBNull.Value);
                update.Parameters.AddWithValue("$content_kind", ToDatabaseContentKind(snapshot.ContentKind));
                update.Parameters.AddWithValue("$preview_is_truncated", snapshot.IsPreviewTruncated ? 1 : 0);
                update.Parameters.AddWithValue("$crc32", unchecked((long)crc32));
                update.Parameters.AddWithValue("$id", clipId);
                if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
                {
                    throw new InvalidOperationException($"Clip {clipId} was not found.");
                }
            }

            await using (var removeFormats = connection.CreateCommand())
            {
                removeFormats.Transaction = (SqliteTransaction)transaction;
                removeFormats.CommandText = "DELETE FROM clip_formats WHERE clip_id = $clip_id;";
                removeFormats.Parameters.AddWithValue("$clip_id", clipId);
                await removeFormats.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var format in snapshot.Formats)
            {
                await using var insertFormat = connection.CreateCommand();
                insertFormat.Transaction = (SqliteTransaction)transaction;
                insertFormat.CommandText = "INSERT INTO clip_formats (clip_id, ordinal, format_name, data) VALUES ($clip_id, $ordinal, $format_name, $data);";
                insertFormat.Parameters.AddWithValue("$clip_id", clipId);
                insertFormat.Parameters.AddWithValue("$ordinal", format.Ordinal);
                insertFormat.Parameters.AddWithValue("$format_name", format.FormatName);
                insertFormat.Parameters.Add("$data", SqliteType.Blob).Value = format.Data.ToArray();
                await insertFormat.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<ClipboardClip>> ListAsync(int take, int skip = 0, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = SelectClipSql + " ORDER BY sticky_clip_order DESC, is_group ASC, clip_order DESC LIMIT $take OFFSET $skip;";
            command.Parameters.AddWithValue("$take", Math.Max(0, take));
            command.Parameters.AddWithValue("$skip", Math.Max(0, skip));
            var clips = new List<ClipboardClip>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                clips.Add(ReadClip(reader));
            }

            return clips;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<ClipboardClip>> ListAsync(ClipboardClipListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            var keyword = query.SearchKeyword?.Trim();
            var useShortKeywordSearch = !string.IsNullOrWhiteSpace(keyword) && keyword.EnumerateRunes().Count() <= 2;
            var useFtsSearch = !string.IsNullOrWhiteSpace(keyword) && !useShortKeywordSearch;
            var kinds = query.ContentKinds?.Distinct().Select(ToDatabaseContentKind).ToArray() ?? [];
            var sourceIds = query.SourceAppPublicIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray()
                ?? (string.IsNullOrWhiteSpace(query.SourceAppPublicId) ? [] : [query.SourceAppPublicId]);
            var categoryCondition = kinds.Length == 0
                ? string.Empty
                : $" AND content_kind IN ({string.Join(", ", kinds.Select((_, index) => $"$content_kind_{index}"))})";
            var sourceCondition = sourceIds.Length == 0 ? string.Empty : $" AND source_app_id IN (SELECT id FROM source_apps WHERE public_id IN ({string.Join(", ", sourceIds.Select((_, index) => $"$source_app_{index}"))}))";
            command.CommandText = SelectClipSql + " WHERE 1 = 1 AND ($favorite_only = 0 OR is_favorite = 1) AND ($pinned_only = 0 OR sticky_clip_order <> $not_sticky)" +
                sourceCondition +
                categoryCondition +
                (useShortKeywordSearch ? " AND search_text LIKE $search_like ESCAPE '\\'" : string.Empty) +
                (useFtsSearch ? " AND id IN (SELECT rowid FROM clip_search_fts WHERE clip_search_fts MATCH $search_fts)" : string.Empty) +
                " ORDER BY sticky_clip_order DESC, is_group ASC, clip_order DESC LIMIT $take OFFSET $skip;";
            command.Parameters.AddWithValue("$favorite_only", query.FavoriteOnly ? 1 : 0);
            command.Parameters.AddWithValue("$pinned_only", query.PinnedOnly ? 1 : 0);
            command.Parameters.AddWithValue("$not_sticky", ClipboardClip.NotSticky);
            for (var index = 0; index < kinds.Length; index++)
            {
                command.Parameters.AddWithValue($"$content_kind_{index}", kinds[index]);
            }
            for (var index = 0; index < sourceIds.Length; index++) command.Parameters.AddWithValue($"$source_app_{index}", sourceIds[index]);
            if (useShortKeywordSearch)
            {
                command.Parameters.AddWithValue("$search_like", $"%{EscapeLikeKeyword(keyword!)}%");
            }
            else if (useFtsSearch)
            {
                command.Parameters.AddWithValue("$search_fts", ToFtsPrefixQuery(keyword!));
            }
            command.Parameters.AddWithValue("$take", Math.Max(0, query.Take));
            command.Parameters.AddWithValue("$skip", Math.Max(0, query.Skip));
            return await ReadClipsAsync(command, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> SetFavoriteAsync(long clipId, bool isFavorite, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE clips SET is_favorite = $is_favorite, favorited_at = CASE WHEN $is_favorite = 1 THEN $favorited_at ELSE NULL END WHERE id = $id;";
            command.Parameters.AddWithValue("$is_favorite", isFavorite ? 1 : 0);
            command.Parameters.AddWithValue("$favorited_at", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            command.Parameters.AddWithValue("$id", clipId);
            return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> SetPinnedAsync(long clipId, bool isPinned, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "UPDATE clips SET sticky_clip_order = CASE WHEN $is_pinned = 1 THEN (SELECT COALESCE(MAX(CASE WHEN sticky_clip_order <> $not_sticky THEN sticky_clip_order END), 0) + 1 FROM clips) ELSE $not_sticky END WHERE id = $id AND is_group = 0;";
            command.Parameters.AddWithValue("$is_pinned", isPinned ? 1 : 0);
            command.Parameters.AddWithValue("$not_sticky", ClipboardClip.NotSticky);
            command.Parameters.AddWithValue("$id", clipId);
            var changed = await command.ExecuteNonQueryAsync(cancellationToken) == 1;
            await transaction.CommitAsync(cancellationToken);
            return changed;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<SourceApplicationListItem>> ListSourceApplicationsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT a.public_id, a.display_name, MAX(CASE WHEN i.size_px = 16 THEN i.file_name END), MAX(CASE WHEN i.size_px = 64 THEN i.file_name END) FROM source_apps a LEFT JOIN source_app_icons i ON i.source_app_id = a.id GROUP BY a.id ORDER BY a.display_name COLLATE NOCASE ASC;";
            var values = new List<SourceApplicationListItem>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) values.Add(new(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
            return values;
        }
        finally { _gate.Release(); }
    }

    public async Task<SourceApplicationDetails?> GetSourceApplicationAsync(string internalId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(internalId);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT a.id, a.public_id, a.display_name, MAX(CASE WHEN i.size_px = 16 THEN i.file_name END), MAX(CASE WHEN i.size_px = 64 THEN i.file_name END) FROM source_apps a LEFT JOIN source_app_icons i ON i.source_app_id = a.id WHERE a.id = $id GROUP BY a.id LIMIT 1;";
            command.Parameters.AddWithValue("$id", internalId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken)
                ? new SourceApplicationDetails(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4))
                : null;
        }
        finally { _gate.Release(); }
    }

    public async Task<string?> ResolveSourceApplicationIdAsync(string publicId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicId);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT id FROM source_apps WHERE public_id = $public_id LIMIT 1;";
            command.Parameters.AddWithValue("$public_id", publicId);
            return (await command.ExecuteScalarAsync(cancellationToken)) as string;
        }
        finally { _gate.Release(); }
    }

    public async Task<int> PruneAsync(
        int maxClips,
        DateTimeOffset? expireBefore = null,
        CancellationToken cancellationToken = default)
    {
        if (maxClips < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxClips));
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var candidates = new HashSet<long>();

            await using (var overLimit = connection.CreateCommand())
            {
                overLimit.Transaction = (SqliteTransaction)transaction;
                overLimit.CommandText = """
                    SELECT id FROM clips
                    WHERE is_group = 0
                      AND shortcut = 0
                      AND parent_id <= 0
                      AND dont_auto_delete = 0
                      AND is_favorite = 0
                      AND sticky_clip_order = $not_sticky
                      AND sticky_clip_group_order = $not_sticky
                    ORDER BY clip_order DESC
                    LIMIT -1 OFFSET $max_clips;
                    """;
                overLimit.Parameters.AddWithValue("$not_sticky", ClipboardClip.NotSticky);
                overLimit.Parameters.AddWithValue("$max_clips", maxClips);
                await using var reader = await overLimit.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    candidates.Add(reader.GetInt64(0));
                }
            }

            if (expireBefore is not null)
            {
                await using var expired = connection.CreateCommand();
                expired.Transaction = (SqliteTransaction)transaction;
                expired.CommandText = """
                    SELECT id FROM clips
                    WHERE last_paste_at < $expire_before
                      AND is_group = 0
                      AND shortcut = 0
                      AND parent_id <= 0
                      AND dont_auto_delete = 0
                      AND is_favorite = 0
                      AND sticky_clip_order = $not_sticky
                      AND sticky_clip_group_order = $not_sticky;
                    """;
                expired.Parameters.AddWithValue("$expire_before", expireBefore.Value.ToUnixTimeSeconds());
                expired.Parameters.AddWithValue("$not_sticky", ClipboardClip.NotSticky);
                await using var reader = await expired.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    candidates.Add(reader.GetInt64(0));
                }
            }

            foreach (var clipId in candidates)
            {
                await QueueDeletionWithinTransactionAsync(connection, transaction, clipId, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return candidates.Count;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> QueueDeletionAsync(long clipId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            if (!await QueueDeletionWithinTransactionAsync(connection, transaction, clipId, cancellationToken))
            {
                var isRecentlyDeleted = await HasActiveDeletionTombstoneWithinTransactionAsync(connection, transaction, clipId, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return isRecentlyDeleted;
            }
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> HasActiveDeletionTombstoneAsync(long clipId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT EXISTS(SELECT 1 FROM clip_deletion_tombstones WHERE clip_id = $clip_id AND expires_at > $now);";
            command.Parameters.AddWithValue("$clip_id", clipId);
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<int> ProcessPendingDeletionsAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        if (batchSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(batchSize));
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var read = connection.CreateCommand();
            read.Transaction = (SqliteTransaction)transaction;
            read.CommandText = "SELECT clip_id FROM pending_clip_deletions ORDER BY queued_at LIMIT $take;";
            read.Parameters.AddWithValue("$take", batchSize);
            var ids = new List<long>();
            await using (var reader = await read.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    ids.Add(reader.GetInt64(0));
                }
            }

            foreach (var clipId in ids)
            {
                await DeleteAssociatedRowsAsync(connection, transaction, clipId, cancellationToken);
            }

            var orphanIconFiles = await FindOrphanIconFilesAsync(connection, transaction, cancellationToken);
            await using (var removeOrphanApps = connection.CreateCommand())
            {
                removeOrphanApps.Transaction = (SqliteTransaction)transaction;
                removeOrphanApps.CommandText = "DELETE FROM source_apps WHERE NOT EXISTS (SELECT 1 FROM clips WHERE clips.source_app_id = source_apps.id);";
                await removeOrphanApps.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            await DeleteUnreferencedIconFilesAsync(connection, orphanIconFiles, cancellationToken);
            return ids.Count;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SqliteConnection> OpenInitializedConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA busy_timeout = {(long)_busyTimeout.TotalMilliseconds}; PRAGMA foreign_keys = ON;";
        await command.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static async Task<ClipboardClip?> GetByCrc32WithinTransactionAsync(SqliteConnection connection, DbTransaction transaction, uint crc32, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = SelectClipSql + " WHERE crc32 = $crc32 LIMIT 1;";
        command.Parameters.AddWithValue("$crc32", unchecked((long)crc32));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadClip(reader) : null;
    }

    private static async Task<double> NextOrderAsync(SqliteConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = "SELECT COALESCE(MAX(clip_order), 0) + 1 FROM clips;";
        return Convert.ToDouble(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task DeleteAssociatedRowsAsync(SqliteConnection connection, DbTransaction transaction, long clipId, CancellationToken cancellationToken)
    {
        foreach (var sql in new[]
                 {
                     "DELETE FROM copy_buffers WHERE clip_id = $clip_id;",
                     "DELETE FROM clip_formats WHERE clip_id = $clip_id;",
                     "DELETE FROM clip_file_icon_index WHERE clip_id = $clip_id;",
                     "DELETE FROM pending_clip_deletions WHERE clip_id = $clip_id;"
                 })
        {
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$clip_id", clipId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task<bool> QueueDeletionWithinTransactionAsync(SqliteConnection connection, DbTransaction transaction, long clipId, CancellationToken cancellationToken)
    {
        await using var delete = connection.CreateCommand();
        delete.Transaction = (SqliteTransaction)transaction;
        delete.CommandText = "DELETE FROM clips WHERE id = $id;";
        delete.Parameters.AddWithValue("$id", clipId);
        if (await delete.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            return false;
        }

        await using var queue = connection.CreateCommand();
        queue.Transaction = (SqliteTransaction)transaction;
        queue.CommandText = "INSERT OR REPLACE INTO pending_clip_deletions (clip_id, queued_at) VALUES ($clip_id, $queued_at);";
        queue.Parameters.AddWithValue("$clip_id", clipId);
        queue.Parameters.AddWithValue("$queued_at", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await queue.ExecuteNonQueryAsync(cancellationToken);

        await using var tombstone = connection.CreateCommand();
        tombstone.Transaction = (SqliteTransaction)transaction;
        tombstone.CommandText = "INSERT OR REPLACE INTO clip_deletion_tombstones (clip_id, deleted_at, expires_at) VALUES ($clip_id, $deleted_at, $expires_at);";
        var deletedAt = DateTimeOffset.UtcNow;
        tombstone.Parameters.AddWithValue("$clip_id", clipId);
        tombstone.Parameters.AddWithValue("$deleted_at", deletedAt.ToUnixTimeSeconds());
        tombstone.Parameters.AddWithValue("$expires_at", deletedAt.Add(DeletionTombstoneLifetime).ToUnixTimeSeconds());
        await tombstone.ExecuteNonQueryAsync(cancellationToken);
        return true;
    }

    private static async Task IndexSpecialFileIconsAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        long clipId,
        IReadOnlyList<ClipboardFormatPayload> formats,
        CancellationToken cancellationToken)
    {
        var dropFiles = formats.FirstOrDefault(format => string.Equals(format.FormatName, ClipboardFormatNames.DropFiles, StringComparison.OrdinalIgnoreCase));
        if (dropFiles is null) return;

        var paths = ClipDescriptionBuilder.ReadDropFiles(dropFiles.Data.Span);
        for (var ordinal = 0; ordinal < paths.Count; ordinal++)
        {
            var path = paths[ordinal];
            var identity = FileIconCacheKeyBuilder.Create(path, Directory.Exists(path));
            if (identity.Kind is not (FileIconCacheKind.Executable or FileIconCacheKind.Filename)) continue;

            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = "INSERT OR REPLACE INTO clip_file_icon_index(clip_id, entry_ordinal, cache_kind, cache_key) VALUES($clip_id, $ordinal, $kind, $key);";
            insert.Parameters.AddWithValue("$clip_id", clipId);
            insert.Parameters.AddWithValue("$ordinal", ordinal);
            insert.Parameters.AddWithValue("$kind", ToDatabaseFileIconCacheKind(identity.Kind));
            insert.Parameters.AddWithValue("$key", identity.CacheKey);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task<bool> HasActiveDeletionTombstoneWithinTransactionAsync(SqliteConnection connection, DbTransaction transaction, long clipId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM clip_deletion_tombstones WHERE clip_id = $clip_id AND expires_at > $now);";
        command.Parameters.AddWithValue("$clip_id", clipId);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0;
    }

    private static async Task PruneExpiredDeletionTombstonesAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM clip_deletion_tombstones WHERE expires_at <= $now;";
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string ToDatabaseFileIconCacheKind(FileIconCacheKind kind)
        => kind switch
        {
            FileIconCacheKind.Directory => "directory",
            FileIconCacheKind.Extension => "extension",
            FileIconCacheKind.Executable => "executable",
            FileIconCacheKind.Filename => "filename",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    private static FileIconCacheKind FromDatabaseFileIconCacheKind(string value)
        => value switch
        {
            "directory" => FileIconCacheKind.Directory,
            "extension" => FileIconCacheKind.Extension,
            "executable" => FileIconCacheKind.Executable,
            "filename" => FileIconCacheKind.Filename,
            _ => throw new InvalidDataException($"Unknown file icon cache kind '{value}'.")
        };

    private static void ValidateFileIconCacheIdentity(FileIconCacheKind kind, string cacheKey, string platform)
    {
        _ = ToDatabaseFileIconCacheKind(kind);
        if (string.IsNullOrWhiteSpace(cacheKey) || cacheKey.Length > 4096) throw new ArgumentException("File icon cache key is required and must be at most 4096 characters.", nameof(cacheKey));
        if (string.IsNullOrWhiteSpace(platform) || platform.Length > 32) throw new ArgumentException("File icon platform is required and must be at most 32 characters.", nameof(platform));
    }

    private static bool IsSafePngFileName(string name)
        => name.Length == 68 && name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && name[..64].All(Uri.IsHexDigit);

    private static async Task<IReadOnlyList<string>> FindOrphanIconFilesAsync(SqliteConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = "SELECT DISTINCT i.file_name FROM source_app_icons i WHERE NOT EXISTS (SELECT 1 FROM clips c WHERE c.source_app_id = i.source_app_id);";
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }
        return values;
    }

    private async Task DeleteUnreferencedIconFilesAsync(SqliteConnection connection, IReadOnlyList<string> fileNames, CancellationToken cancellationToken)
    {
        foreach (var fileName in fileNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsSafeIconFileName(fileName))
            {
                _logger.LogWarning("Skipped unsafe source-icon file name {FileName} during cleanup.", fileName);
                continue;
            }

            await using var check = connection.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM source_app_icons WHERE file_name = $file_name;";
            check.Parameters.AddWithValue("$file_name", fileName);
            if (Convert.ToInt64(await check.ExecuteScalarAsync(cancellationToken)) != 0)
            {
                continue;
            }

            try
            {
                File.Delete(Path.Combine(_iconDirectory, fileName));
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Could not delete orphaned source icon {FileName}.", fileName);
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "Could not delete orphaned source icon {FileName}.", fileName);
            }
        }
    }

    private static bool IsSafeIconFileName(string fileName)
        => !string.IsNullOrWhiteSpace(fileName)
           && string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal)
           && fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    private static ClipboardClip ReadClip(SqliteDataReader reader)
        => new()
        {
            Id = reader.GetInt64(0),
            CreatedAt = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(1)),
            Description = reader.GetString(2),
            Shortcut = reader.GetInt32(3),
            DontAutoDelete = reader.GetInt32(4) != 0,
            Crc32 = unchecked((uint)reader.GetInt64(5)),
            IsGroup = reader.GetInt32(6) != 0,
            ParentId = reader.GetInt64(7),
            QuickPasteText = reader.IsDBNull(8) ? null : reader.GetString(8),
            ClipOrder = reader.GetDouble(9),
            ClipGroupOrder = reader.GetDouble(10),
            GlobalShortcut = reader.GetInt32(11) != 0,
            LastPasteAt = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(12)),
            StickyClipOrder = reader.GetDouble(13),
            StickyClipGroupOrder = reader.GetDouble(14),
            MoveToGroupShortcut = reader.GetInt32(15),
            GlobalMoveToGroupShortcut = reader.GetInt32(16) != 0,
            SourceAppId = reader.IsDBNull(17) ? null : reader.GetString(17),
            IsFavorite = reader.GetInt32(18) != 0,
            FavoritedAt = reader.IsDBNull(19) ? null : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(19)),
            ContentKind = FromDatabaseContentKind(reader.GetString(20)),
            IsPreviewTruncated = reader.GetInt32(21) != 0,
            SourceAttribution = FromDatabaseSourceAttribution(reader.IsDBNull(22) ? null : reader.GetString(22))
        };

    private const string SelectClipSql = """
        SELECT id, created_at, description, shortcut, dont_auto_delete, crc32, is_group, parent_id,
               quick_paste_text, clip_order, clip_group_order, global_shortcut, last_paste_at,
               sticky_clip_order, sticky_clip_group_order, move_to_group_shortcut, global_move_to_group_shortcut, source_app_id, is_favorite, favorited_at, content_kind, preview_is_truncated, source_attribution
        FROM clips
        """;

    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS clips (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            created_at INTEGER NOT NULL,
            description TEXT NOT NULL,
            shortcut INTEGER NOT NULL DEFAULT 0,
            dont_auto_delete INTEGER NOT NULL DEFAULT 0,
            crc32 INTEGER NOT NULL,
            is_group INTEGER NOT NULL DEFAULT 0,
            parent_id INTEGER NOT NULL DEFAULT -1,
            quick_paste_text TEXT,
            clip_order REAL NOT NULL,
            clip_group_order REAL NOT NULL,
            global_shortcut INTEGER NOT NULL DEFAULT 0,
            last_paste_at INTEGER NOT NULL,
            sticky_clip_order REAL NOT NULL DEFAULT -2147483647,
            sticky_clip_group_order REAL NOT NULL DEFAULT -2147483647,
            move_to_group_shortcut INTEGER NOT NULL DEFAULT 0,
            global_move_to_group_shortcut INTEGER NOT NULL DEFAULT 0,
            source_app_id TEXT NULL,
            source_attribution TEXT NOT NULL DEFAULT 'unknown',
            is_favorite INTEGER NOT NULL DEFAULT 0,
            favorited_at INTEGER NULL,
            search_text TEXT NULL,
            content_kind TEXT NOT NULL DEFAULT 'text',
            preview_is_truncated INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS source_apps (
            id TEXT PRIMARY KEY,
            public_id TEXT NOT NULL UNIQUE,
            display_name TEXT NOT NULL,
            platform TEXT NOT NULL,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS source_app_icons (
            source_app_id TEXT NOT NULL,
            size_px INTEGER NOT NULL CHECK(size_px IN (16, 64)),
            file_name TEXT NOT NULL,
            PRIMARY KEY(source_app_id, size_px),
            FOREIGN KEY(source_app_id) REFERENCES source_apps(id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS clip_formats (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            clip_id INTEGER NOT NULL,
            ordinal INTEGER NOT NULL,
            format_name TEXT NOT NULL,
            data BLOB NOT NULL,
            UNIQUE(clip_id, ordinal)
        );

        CREATE TABLE IF NOT EXISTS copy_buffers (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            clip_id INTEGER NOT NULL,
            copy_buffer INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS pending_clip_deletions (
            clip_id INTEGER PRIMARY KEY,
            queued_at INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS clip_deletion_tombstones (
            clip_id INTEGER PRIMARY KEY,
            deleted_at INTEGER NOT NULL,
            expires_at INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS file_icon_cache (
            cache_kind TEXT NOT NULL,
            cache_key TEXT NOT NULL,
            platform TEXT NOT NULL,
            icon_file_name TEXT NOT NULL,
            icon_version TEXT NOT NULL,
            source_fingerprint TEXT NULL,
            created_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL,
            last_accessed_at INTEGER NOT NULL,
            PRIMARY KEY(cache_kind, cache_key, platform)
        );

        CREATE TABLE IF NOT EXISTS clip_file_icon_index (
            clip_id INTEGER NOT NULL,
            entry_ordinal INTEGER NOT NULL,
            cache_kind TEXT NOT NULL,
            cache_key TEXT NOT NULL,
            PRIMARY KEY(clip_id, entry_ordinal)
        );

        CREATE INDEX IF NOT EXISTS idx_clips_crc32 ON clips(crc32);
        CREATE INDEX IF NOT EXISTS idx_clips_top_level ON clips(parent_id, sticky_clip_order DESC, is_group ASC, clip_order DESC);
        CREATE INDEX IF NOT EXISTS idx_clips_in_group ON clips(parent_id, sticky_clip_group_order DESC, is_group ASC, clip_group_order DESC);
        CREATE INDEX IF NOT EXISTS idx_clips_shortcut ON clips(shortcut DESC, global_shortcut DESC);
        CREATE INDEX IF NOT EXISTS idx_formats_clip_format ON clip_formats(clip_id ASC, format_name COLLATE NOCASE ASC);
        CREATE INDEX IF NOT EXISTS idx_copy_buffers_clip ON copy_buffers(clip_id ASC);
        CREATE INDEX IF NOT EXISTS idx_file_icon_cache_special_gc ON file_icon_cache(cache_kind ASC, last_accessed_at ASC);
        CREATE INDEX IF NOT EXISTS idx_clip_file_icon_index_cache ON clip_file_icon_index(cache_kind ASC, cache_key ASC);
        """;

    private static async Task EnsureSourceColumnAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var hasSourceColumn = false;
        await using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(clips);";
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!string.Equals(reader.GetString(1), "source_app_id", StringComparison.OrdinalIgnoreCase)) continue;
                hasSourceColumn = true;
                break;
            }
        }

        if (!hasSourceColumn)
        {
            await using var add = connection.CreateCommand();
            add.CommandText = "ALTER TABLE clips ADD COLUMN source_app_id TEXT NULL;";
            await add.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var index = connection.CreateCommand();
        index.CommandText = "CREATE INDEX IF NOT EXISTS idx_clips_source_app_id ON clips(source_app_id ASC);";
        await index.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureSourceAttributionColumnAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var hasAttributionColumn = false;
        await using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(clips);";
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!string.Equals(reader.GetString(1), "source_attribution", StringComparison.OrdinalIgnoreCase)) continue;
                hasAttributionColumn = true;
                break;
            }
        }

        if (!hasAttributionColumn)
        {
            await using var add = connection.CreateCommand();
            // Existing records were captured before owner attribution existed. Do not claim
            // they were owner-verified merely because an application row happens to be present.
            add.CommandText = "ALTER TABLE clips ADD COLUMN source_attribution TEXT NOT NULL DEFAULT 'unknown';";
            await add.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsureFavoriteColumnAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var hasFavoriteColumn = false;
        await using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(clips);";
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!string.Equals(reader.GetString(1), "is_favorite", StringComparison.OrdinalIgnoreCase)) continue;
                hasFavoriteColumn = true;
                break;
            }
        }

        if (!hasFavoriteColumn)
        {
            await using var add = connection.CreateCommand();
            add.CommandText = "ALTER TABLE clips ADD COLUMN is_favorite INTEGER NOT NULL DEFAULT 0;";
            await add.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var index = connection.CreateCommand();
        index.CommandText = "CREATE INDEX IF NOT EXISTS idx_clips_favorite_order ON clips(is_favorite ASC, sticky_clip_order DESC, clip_order DESC);";
        await index.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureFileIconCacheSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(file_icon_cache);";
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) columns.Add(reader.GetString(1));
        }

        if (!columns.Contains("source_fingerprint"))
        {
            await using var add = connection.CreateCommand();
            add.CommandText = "ALTER TABLE file_icon_cache ADD COLUMN source_fingerprint TEXT NULL;";
            await add.ExecuteNonQueryAsync(cancellationToken);
        }
        if (!columns.Contains("updated_at"))
        {
            await using var add = connection.CreateCommand();
            add.CommandText = "ALTER TABLE file_icon_cache ADD COLUMN updated_at INTEGER NOT NULL DEFAULT 0; UPDATE file_icon_cache SET updated_at = created_at WHERE updated_at = 0;";
            await add.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var schema = connection.CreateCommand();
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS clip_file_icon_index (
                clip_id INTEGER NOT NULL,
                entry_ordinal INTEGER NOT NULL,
                cache_kind TEXT NOT NULL,
                cache_key TEXT NOT NULL,
                PRIMARY KEY(clip_id, entry_ordinal)
            );
            CREATE INDEX IF NOT EXISTS idx_file_icon_cache_special_gc ON file_icon_cache(cache_kind ASC, last_accessed_at ASC);
            CREATE INDEX IF NOT EXISTS idx_clip_file_icon_index_cache ON clip_file_icon_index(cache_kind ASC, cache_key ASC);
            """;
        await schema.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureSearchSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var hasSearchTextColumn = false;
        await using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(clips);";
            await using var reader = await check.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!string.Equals(reader.GetString(1), "search_text", StringComparison.OrdinalIgnoreCase)) continue;
                hasSearchTextColumn = true;
                break;
            }
        }

        if (!hasSearchTextColumn)
        {
            await using var add = connection.CreateCommand();
            add.CommandText = "ALTER TABLE clips ADD COLUMN search_text TEXT NULL;";
            await add.ExecuteNonQueryAsync(cancellationToken);
        }

        var ftsAlreadyExists = false;
        await using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'clip_search_fts' LIMIT 1;";
            ftsAlreadyExists = await exists.ExecuteScalarAsync(cancellationToken) is not null;
        }

        await using (var schema = connection.CreateCommand())
        {
            schema.CommandText = """
                CREATE VIRTUAL TABLE IF NOT EXISTS clip_search_fts USING fts5(
                    search_text,
                    content='clips',
                    content_rowid='id',
                    tokenize='trigram'
                );
                CREATE TRIGGER IF NOT EXISTS clips_search_ai AFTER INSERT ON clips BEGIN
                    INSERT INTO clip_search_fts(rowid, search_text) VALUES (new.id, new.search_text);
                END;
                CREATE TRIGGER IF NOT EXISTS clips_search_ad AFTER DELETE ON clips BEGIN
                    INSERT INTO clip_search_fts(clip_search_fts, rowid, search_text) VALUES ('delete', old.id, old.search_text);
                END;
                CREATE TRIGGER IF NOT EXISTS clips_search_au AFTER UPDATE OF search_text ON clips BEGIN
                    INSERT INTO clip_search_fts(clip_search_fts, rowid, search_text) VALUES ('delete', old.id, old.search_text);
                    INSERT INTO clip_search_fts(rowid, search_text) VALUES (new.id, new.search_text);
                END;
                """;
            await schema.ExecuteNonQueryAsync(cancellationToken);
        }

        if (!ftsAlreadyExists)
        {
            await using var rebuild = connection.CreateCommand();
            rebuild.CommandText = "INSERT INTO clip_search_fts(clip_search_fts) VALUES ('rebuild');";
            await rebuild.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsureCardMetadataColumnsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await EnsureColumnAsync(connection, "favorited_at", "INTEGER NULL", cancellationToken);
        await EnsureColumnAsync(connection, "content_kind", "TEXT NOT NULL DEFAULT 'text'", cancellationToken);
        await EnsureColumnAsync(connection, "preview_is_truncated", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await using var index = connection.CreateCommand();
        index.CommandText = "CREATE INDEX IF NOT EXISTS idx_clips_kind_order ON clips(content_kind ASC, sticky_clip_order DESC, clip_order DESC);";
        await index.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureColumnAsync(SqliteConnection connection, string name, string definition, CancellationToken cancellationToken)
    {
        await using var check = connection.CreateCommand();
        check.CommandText = "SELECT 1 FROM pragma_table_info('clips') WHERE name = $name LIMIT 1;";
        check.Parameters.AddWithValue("$name", name);
        if (await check.ExecuteScalarAsync(cancellationToken) is not null) return;
        await using var add = connection.CreateCommand();
        add.CommandText = $"ALTER TABLE clips ADD COLUMN {name} {definition};";
        await add.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string ToDatabaseContentKind(ClipboardContentKind kind)
        => kind switch { ClipboardContentKind.Image => "image", ClipboardContentKind.File => "file", _ => "text" };

    private static ClipboardContentKind FromDatabaseContentKind(string value)
        => value switch { "image" => ClipboardContentKind.Image, "file" => ClipboardContentKind.File, _ => ClipboardContentKind.Text };

    private static string ToDatabaseSourceAttribution(ClipboardSourceAttribution attribution)
        => attribution is ClipboardSourceAttribution.ClipboardOwner ? "owner" : "unknown";

    private static ClipboardSourceAttribution FromDatabaseSourceAttribution(string? value)
        => string.Equals(value, "owner", StringComparison.OrdinalIgnoreCase)
            ? ClipboardSourceAttribution.ClipboardOwner
            : ClipboardSourceAttribution.Unknown;

    private static string EscapeLikeKeyword(string keyword)
        => keyword.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static string ToFtsPrefixQuery(string keyword)
        => string.Join(' ', keyword.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => $"\"{token.Replace("\"", "\"\"", StringComparison.Ordinal)}\"*"));

    private static async Task<string?> UpsertSourceApplicationAsync(SqliteConnection connection, DbTransaction transaction, ClipboardSourceApplication? source, CancellationToken cancellationToken)
    {
        if (source is null) return null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await using var update = connection.CreateCommand();
        update.Transaction = (SqliteTransaction)transaction;
        update.CommandText = "UPDATE source_apps SET display_name = $display_name, updated_at = $updated_at WHERE id = $id;";
        update.Parameters.AddWithValue("$display_name", source.DisplayName);
        update.Parameters.AddWithValue("$updated_at", now);
        update.Parameters.AddWithValue("$id", source.Id);
        if (await update.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = (SqliteTransaction)transaction;
            insert.CommandText = "INSERT INTO source_apps(id, public_id, display_name, platform, created_at, updated_at) VALUES($id, $public_id, $display_name, $platform, $created_at, $updated_at);";
            insert.Parameters.AddWithValue("$id", source.Id);
            insert.Parameters.AddWithValue("$public_id", Guid.NewGuid().ToString("N"));
            insert.Parameters.AddWithValue("$display_name", source.DisplayName);
            insert.Parameters.AddWithValue("$platform", source.Platform.ToString().ToLowerInvariant());
            insert.Parameters.AddWithValue("$created_at", now);
            insert.Parameters.AddWithValue("$updated_at", now);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        return source.Id;
    }

    private async Task CacheSourceApplicationIconsAsync(
        SqliteConnection connection,
        DbTransaction transaction,
        string sourceApplicationId,
        IReadOnlyList<SourceApplicationIcon> icons,
        CancellationToken cancellationToken)
    {
        foreach (var icon in icons.GroupBy(item => item.SizePx).Select(group => group.First()))
        {
            if (icon.PngBytes.Length > MaximumSourceApplicationIconBytes)
            {
                _logger.LogWarning(
                    "Skipping oversized {SizePx}px source application icon for {SourceApplicationId}; the {ActualBytes}-byte payload exceeds the {MaximumBytes}-byte communication limit.",
                    icon.SizePx,
                    sourceApplicationId,
                    icon.PngBytes.Length,
                    MaximumSourceApplicationIconBytes);
                continue;
            }

            var fileName = await WriteIconFileAsync(icon.PngBytes, cancellationToken);
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "INSERT INTO source_app_icons(source_app_id, size_px, file_name) VALUES($source_app_id, $size_px, $file_name) ON CONFLICT(source_app_id, size_px) DO NOTHING;";
            command.Parameters.AddWithValue("$source_app_id", sourceApplicationId);
            command.Parameters.AddWithValue("$size_px", icon.SizePx);
            command.Parameters.AddWithValue("$file_name", fileName);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private async Task<string> WriteIconFileAsync(ReadOnlyMemory<byte> pngBytes, CancellationToken cancellationToken)
    {
        var fileName = Convert.ToHexString(SHA256.HashData(pngBytes.Span)).ToLowerInvariant() + ".png";
        var target = Path.Combine(_iconDirectory, fileName);
        if (File.Exists(target))
        {
            return fileName;
        }

        var temporary = Path.Combine(_iconDirectory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, pngBytes.ToArray(), cancellationToken);
            try
            {
                File.Move(temporary, target, false);
            }
            catch (IOException) when (File.Exists(target))
            {
                // Another capture wrote the same content-addressed file first.
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        return fileName;
    }

    private static async Task<IReadOnlyList<ClipboardClip>> ReadClipsAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var clips = new List<ClipboardClip>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) clips.Add(ReadClip(reader));
        return clips;
    }
}
