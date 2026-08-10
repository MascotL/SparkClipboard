using System.Text;
using SparkClipboard.Core.Caching;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Files;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;
using SparkClipboard.Core.Services;

var tests = new (string Name, Func<Task> Run)[]
{
    ("builds a multi-format snapshot and CRC", BuildsMultiFormatSnapshotAndCrc),
    ("builds complete searchable text separately from description", BuildsCompleteSearchText),
    ("classifies list content and tracks preview truncation", ClassifiesListContentAndTracksPreviewTruncation),
    ("selects a coherent primary format for multi-format cards", SelectsCoherentPrimaryFormat),
    ("maps stored clips to safe history cards", MapsStoredClipsToSafeHistoryCards),
    ("keeps cursor pages stable after a new capture", KeepsCursorPagesStableAfterNewCapture),
    ("keeps inferred source outside raw clipboard fingerprint", KeepsInferredSourceOutsideRawClipboardFingerprint),
    ("imports and restores copied regular files", ImportsAndRestoresCopiedRegularFiles),
    ("restores prepared snapshots through the gateway", RestoresPreparedSnapshotThroughGateway),
    ("runs delayed Clip maintenance", RunsDelayedClipMaintenance),
    ("cache backfills on miss and hits on repeat reads", CacheBackfillsOnMissAndHitsOnRepeat),
    ("cache invalidates after write and expires by ttl", CacheInvalidatesAfterWriteAndExpiresByTtl),
    ("cache evicts least recently used entries by capacity", CacheEvictsLeastRecentlyUsedEntriesByCapacity)
};
var failed = 0;
foreach (var test in tests)
{
    try { await test.Run(); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {test.Name}"); Console.WriteLine(ex); }
}
Console.WriteLine($"\n{tests.Length - failed}/{tests.Length} tests passed.");
return failed == 0 ? 0 : 1;

static Task BuildsMultiFormatSnapshotAndCrc()
{
    var unicode = Encoding.Unicode.GetBytes("hello\0");
    var snapshot = new ClipboardSnapshot(
    [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, unicode), new ClipboardFormatPayload(1, ClipboardFormatNames.Html, Encoding.UTF8.GetBytes("<b>hello</b>\0"))], DateTimeOffset.UtcNow);
    var reordered = new ClipboardSnapshot(
    [new ClipboardFormatPayload(0, ClipboardFormatNames.Html, Encoding.UTF8.GetBytes("<b>hello</b>\0")), new ClipboardFormatPayload(1, ClipboardFormatNames.UnicodeText, unicode)], DateTimeOffset.UtcNow);
    Assert.Equal("hello", snapshot.Description);
    Assert.True(Crc32ClipFingerprint.Compute(snapshot) != Crc32ClipFingerprint.Compute(reordered), "Format order must affect CRC.");
    return Task.CompletedTask;
}

static Task BuildsCompleteSearchText()
{
    var snapshot = new ClipboardSnapshot(
    [
        new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("first\r\nsecond\0")),
        new ClipboardFormatPayload(1, ClipboardFormatNames.Html, Encoding.UTF8.GetBytes("<b>first</b>\0"))
    ], DateTimeOffset.UtcNow, maxDescriptionLength: 5);

    Assert.Equal("first\nsecond", snapshot.SearchText);
    Assert.Equal("first", snapshot.Description);

    var files = new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.DropFiles, ClipDescriptionBuilder.BuildDropFiles([@"C:\\folder\\one.txt", @"D:\\two.png"]))],
        DateTimeOffset.UtcNow);
    Assert.Equal("one.txt\ntwo.png", files.SearchText);

    var image = new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.Png, new byte[] { 1, 2, 3 })],
        DateTimeOffset.UtcNow);
    Assert.Equal<string?>(null, image.SearchText);
    return Task.CompletedTask;
}

static Task ClassifiesListContentAndTracksPreviewTruncation()
{
    var mixed = new ClipboardSnapshot(
    [
        new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("long text\0")),
        new ClipboardFormatPayload(1, ClipboardFormatNames.Png, new byte[] { 1 }),
        new ClipboardFormatPayload(2, ClipboardFormatNames.DropFiles, ClipDescriptionBuilder.BuildDropFiles([@"C:\\a.txt"]))
    ], DateTimeOffset.UtcNow, maxDescriptionLength: 4);

    Assert.Equal(ClipboardContentKind.File, mixed.ContentKind);
    Assert.True(mixed.IsPreviewTruncated, "A shortened display description must be marked truncated.");

    var image = new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.Png, new byte[] { 1 })], DateTimeOffset.UtcNow);
    Assert.Equal(ClipboardContentKind.Image, image.ContentKind);
    return Task.CompletedTask;
}

static async Task MapsStoredClipsToSafeHistoryCards()
{
    var store = new MemoryClipStore();
    var clips = new ClipboardClipService(store);
    var captured = await clips.CaptureAsync(new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("searchable card text\0"))],
        DateTimeOffset.UtcNow,
        maxDescriptionLength: 8));
    var history = new ClipboardHistoryQueryService(store);
    var page = await history.ListHistoryAsync(new ClipListRequest { PageSize = 10, Categories = [ClipboardContentKind.Text] });

    var item = page.Items.Single();
    Assert.Equal(captured.Id.ToString(), item.Id);
    Assert.Equal(ClipboardContentKind.Text, item.Category);
    Assert.Equal("searchab", ((TextClipPreview)item.Preview).Text);
    Assert.True(((TextClipPreview)item.Preview).IsTruncated, "Card must report display truncation without exposing full search text.");
    Assert.True(item.Format.AvailableRawNames.Contains(ClipboardFormatNames.UnicodeText), "Card exposes format names but not raw format bytes.");
}

static async Task SelectsCoherentPrimaryFormat()
{
    var store = new MemoryClipStore();
    var clips = new ClipboardClipService(store);
    await clips.CaptureAsync(new ClipboardSnapshot(
    [
        new ClipboardFormatPayload(0, ClipboardFormatNames.Text, Encoding.ASCII.GetBytes("table\0")),
        new ClipboardFormatPayload(1, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("table\0")),
        new ClipboardFormatPayload(2, ClipboardFormatNames.Dib, Dib(496, 159))
    ], DateTimeOffset.UtcNow));

    var item = (await new ClipboardHistoryQueryService(store).ListHistoryAsync(new ClipListRequest())).Items.Single();
    Assert.Equal(ClipboardContentKind.Image, item.Category);
    Assert.Equal(ClipboardFormatNames.Dib, item.Format.Primary.RawName);
    Assert.Equal(40L, ((ImageClipPreview)item.Preview).RawByteSize);
}

static async Task KeepsCursorPagesStableAfterNewCapture()
{
    var store = new MemoryClipStore();
    var clips = new ClipboardClipService(store);
    await clips.CaptureAsync(new ClipboardSnapshot([new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("first\0"))], DateTimeOffset.UtcNow));
    await clips.CaptureAsync(new ClipboardSnapshot([new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("second\0"))], DateTimeOffset.UtcNow));
    await clips.CaptureAsync(new ClipboardSnapshot([new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("third\0"))], DateTimeOffset.UtcNow));
    var history = new ClipboardHistoryQueryService(store);

    var first = await history.ListHistoryAsync(new ClipListRequest { PageSize = 1 });
    await clips.CaptureAsync(new ClipboardSnapshot([new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("late\0"))], DateTimeOffset.UtcNow));
    var second = await history.ListHistoryAsync(new ClipListRequest { PageSize = 1, SnapshotId = first.SnapshotId, Cursor = first.NextCursor });

    Assert.Equal("1", first.Items.Single().Id);
    Assert.Equal("2", second.Items.Single().Id);
}

static Task KeepsInferredSourceOutsideRawClipboardFingerprint()
{
    var payload = new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("hello\0"));
    var first = new ClipboardSnapshot(
        [payload],
        DateTimeOffset.UtcNow,
        sourceApplication: new ClipboardSourceApplication(@"C:\\Apps\\First.exe", "First", SourceApplicationPlatform.Windows));
    var second = new ClipboardSnapshot(
        [payload],
        DateTimeOffset.UtcNow,
        sourceApplication: new ClipboardSourceApplication(@"C:\\Apps\\Second.exe", "Second", SourceApplicationPlatform.Windows));

    Assert.Equal("First", first.SourceApplication!.DisplayName);
    Assert.Equal(Crc32ClipFingerprint.Compute(first), Crc32ClipFingerprint.Compute(second));
    return Task.CompletedTask;
}

static async Task ImportsAndRestoresCopiedRegularFiles()
{
    var root = Path.Combine(Path.GetTempPath(), "SparkClipboard", "file-tests", Guid.NewGuid().ToString("N"));
    var source = Path.Combine(root, "source.txt");
    Directory.CreateDirectory(root);
    await File.WriteAllTextAsync(source, "archived bytes");
    var store = new MemoryClipStore();
    var clips = new ClipboardClipService(store);
    var clip = await clips.CaptureAsync(new ClipboardSnapshot(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.DropFiles, ClipDescriptionBuilder.BuildDropFiles([source]))], DateTimeOffset.UtcNow));
    var files = new ImportedFileContentService(clips);
    Assert.Equal(1, (await files.ImportAsync(clip.Id, new FileImportOptions { MaximumFileBytes = 1024 })).ImportedFileCount);
    File.Delete(source);
    var restored = await files.PrepareForRestoreAsync(clip.Id, Path.Combine(root, "recovery"));
    Assert.Equal(1, restored.RestoredPaths.Count);
    Assert.Equal("archived bytes", await File.ReadAllTextAsync(restored.RestoredPaths[0]));
    Assert.True(restored.Snapshot.Formats.All(format => format.FormatName != ClipboardFormatNames.SparkClipboardFileData), "Private format must not be written to Windows clipboard.");
}

static async Task RestoresPreparedSnapshotThroughGateway()
{
    var store = new MemoryClipStore();
    var clips = new ClipboardClipService(store);
    var clip = await clips.CaptureAsync(new ClipboardSnapshot([new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("restore\0"))], DateTimeOffset.UtcNow));
    var gateway = new MemorySnapshotGateway();
    await new ClipboardSnapshotRestoreService(gateway, new ImportedFileContentService(clips)).RestoreAsync(clip.Id, Path.GetTempPath());
    Assert.Equal("restore", gateway.Restored!.Description);
}

static async Task RunsDelayedClipMaintenance()
{
    var store = new MemoryClipStore();
    var clips = new ClipboardClipService(store);
    for (var i = 0; i < 3; i++) await clips.CaptureAsync(new ClipboardSnapshot([new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes($"{i}\0"))], DateTimeOffset.UtcNow));
    var result = await new ClipboardMaintenanceService(store).CleanupAsync(2);
    Assert.Equal(1, result.QueuedClipDeletions);
    Assert.Equal(1, result.DeletedClipPayloadSets);
}

static byte[] Dib(int width, int height)
{
    var data = new byte[40];
    BitConverter.GetBytes(40).CopyTo(data, 0);
    BitConverter.GetBytes(width).CopyTo(data, 4);
    BitConverter.GetBytes(height).CopyTo(data, 8);
    return data;
}

static async Task CacheBackfillsOnMissAndHitsOnRepeat()
{
    var cache = new MemoryCacheStore<string>();
    var loads = 0;
    var first = await cache.GetAsync("key-1", _ => { loads++; return Task.FromResult<string?>("value-a"); });
    var second = await cache.GetAsync("key-1", _ => { loads++; return Task.FromResult<string?>("value-a"); });
    Assert.Equal("value-a", first);
    Assert.Equal("value-a", second);
    Assert.Equal(1, loads);
}

static async Task CacheInvalidatesAfterWriteAndExpiresByTtl()
{
    var cache = new MemoryCacheStore<string>(new CacheOptions { Ttl = TimeSpan.FromMilliseconds(30) });
    var loads = 0;
    _ = await cache.GetAsync("k", _ => { loads++; return Task.FromResult<string?>("old"); });
    Assert.Equal(1, loads);

    cache.Set("k", "new");
    var afterWrite = await cache.GetAsync("k", _ => { loads++; return Task.FromResult<string?>("reload"); });
    Assert.Equal("new", afterWrite);
    Assert.Equal(1, loads);

    await Task.Delay(40);
    var expired = await cache.GetAsync("k", _ => { loads++; return Task.FromResult<string?>("reload"); });
    Assert.Equal("reload", expired);
    Assert.Equal(2, loads);
}

static async Task CacheEvictsLeastRecentlyUsedEntriesByCapacity()
{
    var cache = new MemoryCacheStore<string>(new CacheOptions { Capacity = 2 });
    _ = await cache.GetAsync("a", _ => Task.FromResult<string?>("1"));
    _ = await cache.GetAsync("b", _ => Task.FromResult<string?>("2"));
    _ = await cache.GetAsync("c", _ => Task.FromResult<string?>("3"));

    var aReloaded = await cache.GetAsync("a", _ => Task.FromResult<string?>("reloaded-a"));
    Assert.Equal("reloaded-a", aReloaded);
}

internal sealed class MemoryClipStore : IClipboardClipStore
{
    private readonly List<(ClipboardClip Clip, ClipboardSnapshot Snapshot)> _records = [];
    private readonly HashSet<long> _queued = [];
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<ClipboardClip?> GetByCrc32Async(uint crc32, CancellationToken cancellationToken = default) => Task.FromResult<ClipboardClip?>(_records.Select(x => x.Clip).FirstOrDefault(x => x.Crc32 == crc32));
    public Task<ClipboardClip> SaveAsync(ClipboardSnapshot snapshot, uint crc32, CancellationToken cancellationToken = default)
    {
        var existing = _records.FirstOrDefault(x => x.Clip.Crc32 == crc32);
        if (existing.Clip is not null) return Task.FromResult(existing.Clip);
        var clip = new ClipboardClip { Id = _records.Count + 1, CreatedAt = snapshot.CapturedAt, Description = snapshot.Description, Crc32 = crc32, LastPasteAt = snapshot.CapturedAt, ClipOrder = _records.Count + 1, ClipGroupOrder = _records.Count + 1 };
        _records.Add((clip, snapshot)); return Task.FromResult(clip);
    }
    public Task<ClipboardSnapshot?> LoadSnapshotAsync(long clipId, CancellationToken cancellationToken = default) => Task.FromResult<ClipboardSnapshot?>(_records.FirstOrDefault(x => x.Clip.Id == clipId).Snapshot);
    public Task UpdateSnapshotAsync(long clipId, ClipboardSnapshot snapshot, uint crc32, CancellationToken cancellationToken = default) { var i = _records.FindIndex(x => x.Clip.Id == clipId); if (i < 0) throw new InvalidOperationException(); _records[i] = (_records[i].Clip with { Description = snapshot.Description, Crc32 = crc32 }, snapshot); return Task.CompletedTask; }
    public Task<IReadOnlyList<ClipboardClip>> ListAsync(int take, int skip = 0, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ClipboardClip>>(_records.Select(x => x.Clip).Skip(skip).Take(take).ToArray());
    public Task<int> PruneAsync(int maxClips, DateTimeOffset? expireBefore = null, CancellationToken cancellationToken = default) { foreach (var clip in _records.Skip(maxClips).Select(x => x.Clip.Id)) _queued.Add(clip); return Task.FromResult(_queued.Count); }
    public Task<bool> QueueDeletionAsync(long clipId, CancellationToken cancellationToken = default) => Task.FromResult(_queued.Add(clipId));
    public Task<int> ProcessPendingDeletionsAsync(int batchSize, CancellationToken cancellationToken = default) { var removed = _queued.Take(batchSize).ToArray(); _records.RemoveAll(x => removed.Contains(x.Clip.Id)); _queued.ExceptWith(removed); return Task.FromResult(removed.Length); }
}

internal sealed class MemorySnapshotGateway : IClipboardSnapshotGateway
{
    public ClipboardSnapshot? Restored { get; private set; }
    public Task<ClipboardSnapshotReadResult> TryCaptureSnapshotAsync(ClipboardCaptureOptions options, CancellationToken cancellationToken = default) => Task.FromResult(ClipboardSnapshotReadResult.Empty);
    public Task RestoreSnapshotAsync(ClipboardSnapshot snapshot, bool markAsSelfWrite = true, CancellationToken cancellationToken = default) { Restored = snapshot; return Task.CompletedTask; }
}

internal static class Assert
{
    public static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected '{expected}', got '{actual}'."); }
    public static void True(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
