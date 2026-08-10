using System.Text;
using Microsoft.Data.Sqlite;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Services;
using SparkClipboard.Storage;

var tests = new (string Name, Func<Task> Run)[]
{
    ("stores ordered raw formats", StoresOrderedRawFormats),
    ("stores and filters inferred source applications", StoresAndFiltersInferredSourceApplications),
    ("filters by more than one source application", FiltersByMultipleSourceApplications),
    ("resolves safe source application details for a clip", ResolvesSafeSourceApplicationDetails),
    ("caches source application PNG icons", CachesSourceApplicationPngIcons),
    ("skips source application icons over the communication limit", SkipsOversizedSourceApplicationIcons),
    ("stores favorite and pinned states", StoresFavoriteAndPinnedStates),
    ("persists card metadata and favorite time", PersistsCardMetadataAndFavoriteTime),
    ("searches complete text through FTS", SearchesCompleteTextThroughFts),
    ("searches short text and composes existing filters", SearchesShortTextWithExistingFilters),
    ("filters search results by content category", FiltersSearchResultsByContentCategory),
    ("lists favorites without copy timestamps", ListsFavoritesWithoutCopyTimestamps),
    ("returns updated cards from history actions", ReturnsUpdatedCardsFromHistoryActions),
    ("keeps FTS synchronized with updates and deletes", KeepsFtsSynchronizedWithUpdatesAndDeletes),
    ("preserves favorite clips during retention pruning", PreservesFavoriteClipsDuringRetentionPruning),
    ("migrates a clips table without a source column", MigratesLegacyClipsTableWithoutSourceColumn),
    ("updates imported private file data", UpdatesImportedPrivateFileData),
    ("prunes through the delayed deletion queue", PrunesThroughDelayedDeletionQueue)
};
var failed = 0;
foreach (var test in tests)
{
    try { await test.Run(); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {test.Name}"); Console.WriteLine(ex); }
}
Console.WriteLine($"\n{tests.Length - failed}/{tests.Length} tests passed.");
return failed == 0 ? 0 : 1;

static async Task StoresOrderedRawFormats()
{
    var store = await NewStore();
    var snapshot = Snapshot("Ditto", "<b>Ditto</b>");
    var saved = await store.SaveAsync(snapshot, Crc32ClipFingerprint.Compute(snapshot));
    var loaded = await store.LoadSnapshotAsync(saved.Id);
    Assert.True(loaded is not null && loaded.Formats.Count == 2, "Raw format rows should round-trip.");
    Assert.Equal(ClipboardFormatNames.UnicodeText, loaded!.Formats[0].FormatName);
    Assert.Equal(ClipboardFormatNames.Html, loaded.Formats[1].FormatName);
}

static async Task StoresAndFiltersInferredSourceApplications()
{
    var store = await NewStore();
    var edge = new ClipboardSourceApplication(@"C:\\Program Files\\Edge\\msedge.exe", "msedge", SourceApplicationPlatform.Windows);
    var word = new ClipboardSourceApplication(@"C:\\Program Files\\Office\\WINWORD.EXE", "WINWORD", SourceApplicationPlatform.Windows);
    var edgeClip = await store.SaveAsync(Snapshot("edge", source: edge, sourceAttribution: ClipboardSourceAttribution.ClipboardOwner), 1001);
    await store.SaveAsync(Snapshot("word", source: word), 1002);

    Assert.Equal(edge.Id, edgeClip.SourceAppId);
    Assert.Equal(ClipboardSourceAttribution.ClipboardOwner, edgeClip.SourceAttribution);
    var apps = await store.ListSourceApplicationsAsync();
    Assert.Equal(2, apps.Count);
    var storedEdge = apps.Single(app => app.DisplayName == "msedge");
    Assert.Equal(edge.Id, await store.ResolveSourceApplicationIdAsync(storedEdge.PublicId));
    var filtered = await store.ListAsync(new ClipboardClipListQuery { SourceAppPublicId = storedEdge.PublicId });
    Assert.Equal(1, filtered.Count);
    Assert.Equal(edgeClip.Id, filtered[0].Id);
    Assert.Equal(ClipboardSourceAttribution.ClipboardOwner, filtered[0].SourceAttribution);
}

static async Task CachesSourceApplicationPngIcons()
{
    var root = Path.Combine(Path.GetTempPath(), "SparkClipboard", "storage-tests", Guid.NewGuid().ToString("N"));
    var iconsDirectory = Path.Combine(root, "resources", "app-icons");
    var store = new DittoClipboardStore(new SqliteStorageOptions
    {
        DatabasePath = Path.Combine(root, "clipboard.db"),
        ResourceDirectory = Path.Combine(root, "resources")
    });
    await store.InitializeAsync();
    var source = new ClipboardSourceApplication(@"C:\Apps\notepad.exe", "Notepad", SourceApplicationPlatform.Windows);
    var snapshot = new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("icon\0"))],
        DateTimeOffset.UtcNow,
        sourceApplication: source,
        sourceApplicationIcons:
        [
            new SourceApplicationIcon(16, PngBytes(16)),
            new SourceApplicationIcon(64, PngBytes(64))
        ]);

    var saved = await store.SaveAsync(snapshot, Crc32ClipFingerprint.Compute(snapshot));

    var app = (await store.ListSourceApplicationsAsync()).Single();
    Assert.True(app.Icon16FileName is not null && File.Exists(Path.Combine(iconsDirectory, app.Icon16FileName)), "16px icon should be cached as a file.");
    Assert.True(app.Icon64FileName is not null && File.Exists(Path.Combine(iconsDirectory, app.Icon64FileName)), "64px icon should be cached as a file.");

    await store.QueueDeletionAsync(saved.Id);
    await store.ProcessPendingDeletionsAsync(100);
    Assert.Equal(0, (await store.ListSourceApplicationsAsync()).Count);
    Assert.True(!File.Exists(Path.Combine(iconsDirectory, app.Icon16FileName!)), "Unreferenced 16px icon should be removed.");
    Assert.True(!File.Exists(Path.Combine(iconsDirectory, app.Icon64FileName!)), "Unreferenced 64px icon should be removed.");
}

static async Task SkipsOversizedSourceApplicationIcons()
{
    var store = await NewStore();
    var source = new ClipboardSourceApplication(@"C:\Apps\large-icon.exe", "Large icon", SourceApplicationPlatform.Windows);
    var oversizedIcon = new byte[64 * 1024 + 1];
    PngBytes(16).CopyTo(oversizedIcon, 0);
    var snapshot = new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("large icon\0"))],
        DateTimeOffset.UtcNow,
        sourceApplication: source,
        sourceApplicationIcons:
        [
            new SourceApplicationIcon(16, PngBytes(16)),
            new SourceApplicationIcon(64, oversizedIcon)
        ]);

    await store.SaveAsync(snapshot, Crc32ClipFingerprint.Compute(snapshot));

    var app = (await store.ListSourceApplicationsAsync()).Single();
    Assert.True(app.Icon16FileName is not null, "Icons within the communication limit must remain available.");
    Assert.True(app.Icon64FileName is null, "Oversized source icons must not be exposed through the resource protocol.");
}

static async Task FiltersByMultipleSourceApplications()
{
    var store = await NewStore();
    var first = new ClipboardSourceApplication(@"C:\\Apps\\first.exe", "First", SourceApplicationPlatform.Windows);
    var second = new ClipboardSourceApplication(@"C:\\Apps\\second.exe", "Second", SourceApplicationPlatform.Windows);
    var third = new ClipboardSourceApplication(@"C:\\Apps\\third.exe", "Third", SourceApplicationPlatform.Windows);
    await store.SaveAsync(Snapshot("first", source: first), 1201);
    await store.SaveAsync(Snapshot("second", source: second), 1202);
    await store.SaveAsync(Snapshot("third", source: third), 1203);
    var apps = await store.ListSourceApplicationsAsync();
    var selected = apps.Where(app => app.DisplayName is "First" or "Third").Select(app => app.PublicId).ToArray();

    var clips = await store.ListAsync(new ClipboardClipListQuery { SourceAppPublicIds = selected });
    Assert.Equal(2, clips.Count);
}

static async Task ResolvesSafeSourceApplicationDetails()
{
    var store = await NewStore();
    var source = new ClipboardSourceApplication(@"C:\\Apps\\notepad.exe", "Notepad", SourceApplicationPlatform.Windows);
    var clip = await store.SaveAsync(Snapshot("source", source: source), 1501);

    var details = await store.GetSourceApplicationAsync(clip.SourceAppId!);
    Assert.True(details is not null, "A clip source must resolve to its safe public record.");
    Assert.Equal("Notepad", details!.DisplayName);
    Assert.True(details.PublicId.Length > 0, "The UI identifier must be public and opaque.");
}

static async Task StoresFavoriteAndPinnedStates()
{
    var store = await NewStore();
    var first = await store.SaveAsync(Snapshot("first"), 2001);
    var second = await store.SaveAsync(Snapshot("second"), 2002);
    await store.SetFavoriteAsync(first.Id, true);
    await store.SetPinnedAsync(second.Id, true);

    var favorites = await store.ListAsync(new ClipboardClipListQuery { FavoriteOnly = true });
    var pinned = await store.ListAsync(new ClipboardClipListQuery { PinnedOnly = true });
    var all = await store.ListAsync(10);

    Assert.Equal(first.Id, favorites.Single().Id);
    Assert.Equal(second.Id, pinned.Single().Id);
    Assert.True(favorites.Single().IsFavorite, "Favorite query should return favorite state.");
    Assert.True(all[0].Id == second.Id && all[0].IsPinned, "Pinned clips should be ordered before regular clips.");
}

static async Task PersistsCardMetadataAndFavoriteTime()
{
    var store = await NewStore();
    var snapshot = new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.Png, new byte[] { 1 })],
        DateTimeOffset.UtcNow,
        maxDescriptionLength: 2);
    var clip = await store.SaveAsync(snapshot, 3501);
    await store.SetFavoriteAsync(clip.Id, true);
    var loaded = (await store.ListAsync(10)).Single();

    Assert.Equal(ClipboardContentKind.Image, loaded.ContentKind);
    Assert.True(loaded.IsPreviewTruncated, "Stored card metadata should preserve preview truncation.");
    Assert.True(loaded.FavoritedAt is not null, "Favoriting should record its timestamp.");
}

static async Task SearchesCompleteTextThroughFts()
{
    var store = await NewStore();
    var clip = await store.SaveAsync(Snapshot("prefix searchable tail"), 4001);
    var matches = await store.ListAsync(new ClipboardClipListQuery { SearchKeyword = "searchable" });
    Assert.Equal(clip.Id, matches.Single().Id);
}

static async Task SearchesShortTextWithExistingFilters()
{
    var store = await NewStore();
    var favorite = await store.SaveAsync(Snapshot("甲乙丙 searchable"), 4101);
    await store.SetFavoriteAsync(favorite.Id, true);
    await store.SaveAsync(Snapshot("甲乙 other"), 4102);

    var shortMatches = await store.ListAsync(new ClipboardClipListQuery { SearchKeyword = "甲", FavoriteOnly = true });
    var longMatches = await store.ListAsync(new ClipboardClipListQuery { SearchKeyword = "arch" });
    Assert.Equal(favorite.Id, shortMatches.Single().Id);
    Assert.Equal(favorite.Id, longMatches.Single().Id);
    Assert.Equal(0, (await store.ListAsync(new ClipboardClipListQuery { SearchKeyword = "%" })).Count);
}

static async Task FiltersSearchResultsByContentCategory()
{
    var store = await NewStore();
    var text = await store.SaveAsync(Snapshot("shared token"), 4151);
    await store.SaveAsync(new ClipboardSnapshot([new ClipboardFormatPayload(0, ClipboardFormatNames.Png, new byte[] { 1 })], DateTimeOffset.UtcNow), 4152);

    var textOnly = await store.ListAsync(new ClipboardClipListQuery
    {
        ContentKinds = [ClipboardContentKind.Text],
        SearchKeyword = "shared"
    });
    var imageOnly = await store.ListAsync(new ClipboardClipListQuery { ContentKinds = [ClipboardContentKind.Image] });

    Assert.Equal(text.Id, textOnly.Single().Id);
    Assert.Equal(ClipboardContentKind.Image, imageOnly.Single().ContentKind);
}

static async Task ListsFavoritesWithoutCopyTimestamps()
{
    var store = await NewStore();
    var saved = await store.SaveAsync(Snapshot("favorite phrase"), 4171);
    await store.SetFavoriteAsync(saved.Id, true);
    var service = new ClipboardHistoryQueryService(store);

    var page = await service.ListFavoritesAsync(new ClipListRequest { PageSize = 10 });
    var item = page.Items.Single();
    Assert.Equal(saved.Id.ToString(), item.Id);
    Assert.Equal<DateTimeOffset?>(null, item.CreatedAt);
    Assert.True(item.FavoritedAt is not null, "Favorite cards expose their favorite time rather than copy time.");
}

static async Task ReturnsUpdatedCardsFromHistoryActions()
{
    var store = await NewStore();
    var saved = await store.SaveAsync(Snapshot("action target"), 4181);
    var service = new ClipboardHistoryQueryService(store);

    var favorite = await service.SetFavoriteAsync(saved.Id.ToString(), true);
    var pinned = await service.SetPinnedAsync(saved.Id.ToString(), true);
    var deleted = await service.DeleteAsync(saved.Id.ToString());
    var repeatedDelete = await service.DeleteAsync(saved.Id.ToString());

    Assert.True(favorite.IsFavorite, "Favorite action must return the updated card.");
    Assert.True(pinned.IsPinned, "Pin action must return the updated card.");
    Assert.True(deleted.Deleted, "Delete action must confirm deletion.");
    Assert.Equal(saved.Id.ToString(), deleted.Id);
    Assert.True(repeatedDelete.Deleted, "Recently deleted clips must keep the documented idempotent delete result.");
}

static async Task KeepsFtsSynchronizedWithUpdatesAndDeletes()
{
    var store = await NewStore();
    var clip = await store.SaveAsync(Snapshot("before needle"), 4201);
    await store.UpdateSnapshotAsync(clip.Id, Snapshot("after replacement"), 4202);
    Assert.Equal(0, (await store.ListAsync(new ClipboardClipListQuery { SearchKeyword = "needle" })).Count);
    Assert.Equal(clip.Id, (await store.ListAsync(new ClipboardClipListQuery { SearchKeyword = "replacement" })).Single().Id);

    await store.QueueDeletionAsync(clip.Id);
    await store.ProcessPendingDeletionsAsync(100);
    Assert.Equal(0, (await store.ListAsync(new ClipboardClipListQuery { SearchKeyword = "replacement" })).Count);
}

static async Task PreservesFavoriteClipsDuringRetentionPruning()
{
    var store = await NewStore();
    var favorite = await store.SaveAsync(Snapshot("favorite"), 3001);
    await store.SetFavoriteAsync(favorite.Id, true);
    await store.SaveAsync(Snapshot("normal one"), 3002);
    await store.SaveAsync(Snapshot("normal two"), 3003);

    Assert.Equal(1, await store.PruneAsync(1));
    await store.ProcessPendingDeletionsAsync(100);

    Assert.True(await store.LoadSnapshotAsync(favorite.Id) is not null, "Favorite clips must survive ordinary history pruning.");
}

static async Task MigratesLegacyClipsTableWithoutSourceColumn()
{
    var path = Path.Combine(Path.GetTempPath(), "SparkClipboard", "storage-tests", Guid.NewGuid().ToString("N"), "clipboard.db");
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    await using (var connection = new SqliteConnection($"Data Source={path}"))
    {
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE clips (
                id INTEGER PRIMARY KEY AUTOINCREMENT, created_at INTEGER NOT NULL, description TEXT NOT NULL,
                shortcut INTEGER NOT NULL DEFAULT 0, dont_auto_delete INTEGER NOT NULL DEFAULT 0, crc32 INTEGER NOT NULL,
                is_group INTEGER NOT NULL DEFAULT 0, parent_id INTEGER NOT NULL DEFAULT -1, quick_paste_text TEXT,
                clip_order REAL NOT NULL, clip_group_order REAL NOT NULL, global_shortcut INTEGER NOT NULL DEFAULT 0,
                last_paste_at INTEGER NOT NULL, sticky_clip_order REAL NOT NULL DEFAULT -2147483647,
                sticky_clip_group_order REAL NOT NULL DEFAULT -2147483647, move_to_group_shortcut INTEGER NOT NULL DEFAULT 0,
                global_move_to_group_shortcut INTEGER NOT NULL DEFAULT 0
            );
            """;
        await command.ExecuteNonQueryAsync();
    }

    var store = new DittoClipboardStore(new SqliteStorageOptions { DatabasePath = path });
    await store.InitializeAsync();
    var snapshot = Snapshot("migrated");
    var saved = await store.SaveAsync(snapshot, Crc32ClipFingerprint.Compute(snapshot));
    Assert.Equal("migrated", (await store.LoadSnapshotAsync(saved.Id))!.Description);
    Assert.Equal(ClipboardSourceAttribution.Unknown, (await store.GetByIdAsync(saved.Id))!.SourceAttribution);
}

static async Task UpdatesImportedPrivateFileData()
{
    var store = await NewStore();
    var first = Snapshot("before");
    var saved = await store.SaveAsync(first, Crc32ClipFingerprint.Compute(first));
    var updated = new ClipboardSnapshot(
    [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("after\0")), new ClipboardFormatPayload(1, ClipboardFormatNames.SparkClipboardFileData, new byte[] { 1, 2, 3 })], DateTimeOffset.UtcNow);
    await store.UpdateSnapshotAsync(saved.Id, updated, Crc32ClipFingerprint.Compute(updated));
    var loaded = await store.LoadSnapshotAsync(saved.Id);
    Assert.Equal("after", loaded!.Description);
    Assert.Equal(2, loaded.Formats.Count);
}

static async Task PrunesThroughDelayedDeletionQueue()
{
    var store = await NewStore();
    long oldest = 0;
    for (var i = 0; i < 3; i++) { var snapshot = Snapshot($"clip {i}"); var saved = await store.SaveAsync(snapshot, Crc32ClipFingerprint.Compute(snapshot)); if (i == 0) oldest = saved.Id; }
    Assert.Equal(1, await store.PruneAsync(2));
    Assert.Equal(1, await store.ProcessPendingDeletionsAsync(10));
    Assert.True(await store.LoadSnapshotAsync(oldest) is null, "Queued Clip data should be deleted.");
}

static async Task<DittoClipboardStore> NewStore()
{
    var path = Path.Combine(Path.GetTempPath(), "SparkClipboard", "storage-tests", Guid.NewGuid().ToString("N"), "clipboard.db");
    var store = new DittoClipboardStore(new SqliteStorageOptions { DatabasePath = path });
    await store.InitializeAsync();
    return store;
}

static ClipboardSnapshot Snapshot(
    string text,
    string? html = null,
    ClipboardSourceApplication? source = null,
    ClipboardSourceAttribution sourceAttribution = ClipboardSourceAttribution.Unknown)
{
    var formats = new List<ClipboardFormatPayload> { new(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes(text + '\0')) };
    if (html is not null) formats.Add(new ClipboardFormatPayload(1, ClipboardFormatNames.Html, Encoding.UTF8.GetBytes(html + '\0')));
    return new ClipboardSnapshot(formats, DateTimeOffset.UtcNow, sourceApplication: source, sourceAttribution: sourceAttribution);
}

static byte[] PngBytes(int sizePx)
    => [137, 80, 78, 71, 13, 10, 26, 10, (byte)sizePx];

internal static class Assert
{
    public static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected '{expected}', got '{actual}'."); }
    public static void True(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
