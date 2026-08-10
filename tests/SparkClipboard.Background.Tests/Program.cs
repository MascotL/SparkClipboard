using SparkClipboard.Background.Clipboard;
using SparkClipboard.Background.Config;
using SparkClipboard.Background.Files;
using SparkClipboard.Background.SourceApplications;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Files;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;
using SparkClipboard.Core.Services;
using Microsoft.Extensions.Logging;

var tests = new (string Name, Func<Task> Run)[]
{
    ("config reads defaults and resets values", ConfigReadsDefaultsAndResetsValues),
    ("appearance font configuration returns, validates and resets its effective value", AppearanceFontConfigurationWorks),
    ("navigation configuration exposes one validated binding per configured action", NavigationConfigurationWorks),
    ("presentation policy applies the configured format order", PresentationPolicyAppliesConfiguredFormatOrder),
    ("text sync-loop protection uses a sliding ten-second cache", TextSyncLoopProtectionUsesSlidingCache),
    ("snapshot coordinator suppresses a protected text loop before storage", SnapshotCoordinatorSuppressesTextLoop),
    ("snapshot coordinator captures raw clipboard formats", SnapshotCoordinatorCapturesRawFormats),
    ("snapshot coordinator logs captured preview", SnapshotCoordinatorLogsCapturedPreview),
    ("snapshot coordinator skips self writes", SnapshotCoordinatorSkipsSelfWrites)
    ,("snapshot coordinator excludes configured source before capture", SnapshotCoordinatorExcludesConfiguredSourceBeforeCapture),
    ("snapshot coordinator records and logs detected source", SnapshotCoordinatorRecordsAndLogsDetectedSource),
    ("source application service persists resolved exclusion rules", SourceApplicationServicePersistsResolvedExclusionRules)
    ,("file icon resolver caches a shell icon without exposing its source path", FileIconResolverCachesShellIcon)
};

var failed = 0;
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FAIL {test.Name}");
        Console.WriteLine(ex);
    }
}

Console.WriteLine();
Console.WriteLine($"{tests.Length - failed}/{tests.Length} tests passed.");
return failed == 0 ? 0 : 1;

static async Task ConfigReadsDefaultsAndResetsValues()
{
    var config = new SqliteConfigService(NewConfigPath());
    await config.InitializeAsync();

    Assert.Equal("true", await config.GetAsync(ConfigKeys.ClipboardMonitoringEnabled));
    Assert.Equal("104857600", await config.GetAsync(ConfigKeys.CaptureRawMaximumTotalBytes));
    Assert.Equal("[]", await config.GetAsync(ConfigKeys.CaptureRawFormatNames));
    Assert.Equal("false", await config.GetAsync(ConfigKeys.CaptureTextSyncLoopProtectionEnabled));
    Assert.Equal("Microsoft YaHei UI", await config.GetAsync(ConfigKeys.AppearanceTextFontFamily));
    Assert.Equal("[\"CF_HDROP\",\"SparkClipboard File Data\",\"PNG\",\"CF_DIB\",\"HTML Format\",\"Rich Text Format\",\"CF_UNICODETEXT\",\"CF_TEXT\"]", await config.GetAsync(ConfigKeys.DisplayPrimaryFormatOrder));
    Assert.Equal("ArrowUp", await config.GetAsync(ConfigKeys.ClipboardNavigationMovePrevious));
    Assert.Equal("Shift+Tab", await config.GetAsync(ConfigKeys.ClipboardNavigationFocusPrevious));
    Assert.Equal("Enter", await config.GetAsync(ConfigKeys.ClipboardNavigationActivate));
    Assert.Equal(9, (await config.GetGroupAsync("clipboard.navigation")).Count);
    await config.SetAsync(ConfigKeys.ClipboardNavigationActivate, "Ctrl+Enter");
    Assert.Equal("Ctrl+Enter", await config.GetAsync(ConfigKeys.ClipboardNavigationActivate));
    await config.ResetAsync(ConfigKeys.ClipboardNavigationActivate);
    Assert.Equal("Enter", await config.GetAsync(ConfigKeys.ClipboardNavigationActivate));
    await config.SetAsync(ConfigKeys.ClipboardMonitoringEnabled, "false");
    Assert.Equal("false", await config.GetAsync(ConfigKeys.ClipboardMonitoringEnabled));
    await config.ResetAsync(ConfigKeys.ClipboardMonitoringEnabled);
    Assert.Equal("true", await config.GetAsync(ConfigKeys.ClipboardMonitoringEnabled));
}

static async Task AppearanceFontConfigurationWorks()
{
    var service = new AppearanceConfigurationService(new SqliteConfigService(NewConfigPath()));
    Assert.Equal("Microsoft YaHei UI", await service.GetTextFontAsync());
    Assert.Equal("Segoe UI Variable", await service.SetTextFontAsync("  Segoe UI Variable  "));
    Assert.Equal("Segoe UI Variable", await service.GetTextFontAsync());
    Assert.Equal("Microsoft YaHei UI", await service.ResetTextFontAsync());

    try
    {
        await service.SetTextFontAsync("\u0001");
        throw new InvalidOperationException("A control character must be rejected.");
    }
    catch (ArgumentException)
    {
        // Expected.
    }
}

static async Task NavigationConfigurationWorks()
{
    var config = new SqliteConfigService(NewConfigPath());
    var navigation = new ClipboardNavigationConfigurationService(config);
    var defaults = await navigation.GetBindingsAsync();

    Assert.Equal("ArrowDown", defaults.MoveNext.Single().Key);
    Assert.False(defaults.MoveNext.Single().Ctrl, "ArrowDown default must not require Ctrl.");
    Assert.True(defaults.FocusPrevious.Single().Shift, "Shift+Tab default must require Shift.");

    await config.SetAsync(ConfigKeys.ClipboardNavigationMoveNext, "Ctrl+ArrowDown");
    var customized = await navigation.GetBindingsAsync();
    Assert.True(customized.MoveNext.Single().Ctrl, "Ctrl+ArrowDown customization must require Ctrl.");
    Assert.Equal("ArrowDown", customized.MoveNext.Single().Key);

    await config.SetAsync(ConfigKeys.ClipboardNavigationPreviewStart, "Disabled");
    Assert.Equal(0, (await navigation.GetBindingsAsync()).PreviewStart.Count);
}

static async Task FileIconResolverCachesShellIcon()
{
    var root = Path.Combine(Path.GetTempPath(), "SparkClipboard", "file-icon-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    var file = Path.Combine(root, "sample.txt");
    await File.WriteAllTextAsync(file, "sample");
    try
    {
        var store = new InMemoryClipStore();
        var clip = await store.SaveAsync(new ClipboardSnapshot(
            [new ClipboardFormatPayload(0, ClipboardFormatNames.DropFiles, ClipDescriptionBuilder.BuildDropFiles([file]))],
            DateTimeOffset.UtcNow), 1);
        var provider = new RecordingFileIconProvider();
        var resources = new MemoryFileIconResourceStore();
        var resolver = new FileIconResolver(store, provider, resources);

        var first = await resolver.ResolveAsync(clip.Id, $"{clip.Id}:0");
        var second = await resolver.ResolveAsync(clip.Id, $"{clip.Id}:0");

        Assert.True(first.Exists && first.IconKey is not null, "Existing file should receive a controlled icon resource key.");
        Assert.Equal(first.IconKey, second.IconKey);
        Assert.Equal(1, provider.Calls);
    }
    finally
    {
        Directory.Delete(root, recursive: true);
    }
}

static async Task PresentationPolicyAppliesConfiguredFormatOrder()
{
    var config = new SqliteConfigService(NewConfigPath());
    using var policy = new ConfigClipboardPresentationPolicy(config);
    await policy.InitializeAsync();
    var formats = new[]
    {
        new ClipboardFormatPayload(0, ClipboardFormatNames.Text, new byte[] { 1 }),
        new ClipboardFormatPayload(1, ClipboardFormatNames.UnicodeText, new byte[] { 2 }),
        new ClipboardFormatPayload(2, ClipboardFormatNames.Dib, new byte[] { 3 })
    };
    Assert.Equal(ClipboardFormatNames.Dib, policy.Select(formats).PrimaryFormat.FormatName);

    await config.SetAsync(ConfigKeys.DisplayPrimaryFormatOrder, "[\"CF_UNICODETEXT\",\"CF_DIB\"]");
    await policy.ReloadAsync();
    Assert.Equal(ClipboardFormatNames.UnicodeText, policy.Select(formats).PrimaryFormat.FormatName);
}

static Task TextSyncLoopProtectionUsesSlidingCache()
{
    var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
    var protection = new TextSyncLoopProtection(clock, TimeSpan.FromSeconds(10));
    var original = Snapshot("A\r\n\r\nB");
    var firstExpansion = Snapshot("A\n\n\n\nB");
    var secondExpansion = Snapshot("A\n\n\n\n\n\n\n\nB");
    var insertedSingleBlankLines = Snapshot("A\n\nB\n\nC");
    var originalWithoutBlankLines = Snapshot("A\nB\nC");

    Assert.False(protection.Observe(original, Crc32ClipFingerprint.Compute(original)).IsSuppressed, "First observation must be captured normally.");
    clock.Advance(TimeSpan.FromSeconds(1));
    Assert.True(protection.Observe(firstExpansion, Crc32ClipFingerprint.Compute(firstExpansion)).IsSuppressed, "An expanded-blank-line version must be suppressed.");
    clock.Advance(TimeSpan.FromSeconds(9));
    Assert.True(protection.Observe(secondExpansion, Crc32ClipFingerprint.Compute(secondExpansion)).IsSuppressed, "A matching observation must renew the ten-second lifetime.");
    clock.Advance(TimeSpan.FromSeconds(10.1));
    Assert.False(protection.Observe(original, Crc32ClipFingerprint.Compute(original)).IsSuppressed, "The chain must expire after ten seconds of inactivity.");
    Assert.False(protection.Observe(originalWithoutBlankLines, Crc32ClipFingerprint.Compute(originalWithoutBlankLines)).IsSuppressed, "A new text chain must be observed normally.");
    clock.Advance(TimeSpan.FromSeconds(1));
    Assert.True(protection.Observe(insertedSingleBlankLines, Crc32ClipFingerprint.Compute(insertedSingleBlankLines)).IsSuppressed, "Single blank lines inserted between every text line must be treated as sync-loop expansion.");
    return Task.CompletedTask;
}

static async Task SnapshotCoordinatorSuppressesTextLoop()
{
    var config = new SqliteConfigService(NewConfigPath());
    await config.InitializeAsync();
    await config.SetAsync(ConfigKeys.CaptureTextSyncLoopProtectionEnabled, "true");
    var store = new InMemoryClipStore();
    var gateway = new FakeSnapshotGateway { Next = Snapshot("A\r\n\r\nB") };
    using var coordinator = new ClipboardSnapshotCaptureCoordinator(
        new FakeClipboardMonitor(), gateway, new ClipboardClipService(store), config);

    await coordinator.StartAsync();
    await coordinator.ProcessCurrentClipboardAsync();
    gateway.Next = Snapshot("A\n\n\n\nB");
    await coordinator.ProcessCurrentClipboardAsync();

    Assert.Equal(1, (await coordinator.LoadHistoryAsync()).Count);
}


static async Task SnapshotCoordinatorCapturesRawFormats()
{
    var config = new SqliteConfigService(NewConfigPath());
    var monitor = new FakeClipboardMonitor();
    var gateway = new FakeSnapshotGateway { Next = Snapshot("hello") };
    var store = new InMemoryClipStore();
    using var coordinator = new ClipboardSnapshotCaptureCoordinator(
        monitor, gateway, new ClipboardClipService(store), config);

    await coordinator.StartAsync();
    await coordinator.ProcessCurrentClipboardAsync();

    var clips = await coordinator.LoadHistoryAsync();
    Assert.True(monitor.IsRunning, "Monitoring should start when enabled.");
    Assert.Equal(1, clips.Count);
    Assert.Equal("hello", clips[0].Description);
    Assert.True(
        gateway.LastOptions!.EnabledFormatNames.Count == 0,
        "An empty default filter must instruct the gateway to capture every materializable format.");
}

static async Task SnapshotCoordinatorLogsCapturedPreview()
{
    var config = new SqliteConfigService(NewConfigPath());
    var log = new CapturingLogger();
    using var coordinator = new ClipboardSnapshotCaptureCoordinator(
        new FakeClipboardMonitor(), new FakeSnapshotGateway { Next = Snapshot("preview text") },
        new ClipboardClipService(new InMemoryClipStore()), config, log);

    await coordinator.StartAsync();
    await coordinator.ProcessCurrentClipboardAsync();

    Assert.True(log.Messages.Any(message => message.Contains("preview text", StringComparison.Ordinal)), "Captured Clip preview should be logged.");
}

static async Task SnapshotCoordinatorSkipsSelfWrites()
{
    var config = new SqliteConfigService(NewConfigPath());
    var store = new InMemoryClipStore();
    using var coordinator = new ClipboardSnapshotCaptureCoordinator(
        new FakeClipboardMonitor(),
        new FakeSnapshotGateway { IsSelfWrite = true, Next = Snapshot("self") },
        new ClipboardClipService(store),
        config);

    await coordinator.StartAsync();
    await coordinator.ProcessCurrentClipboardAsync();

    Assert.Equal(0, (await coordinator.LoadHistoryAsync()).Count);
}

static async Task SnapshotCoordinatorExcludesConfiguredSourceBeforeCapture()
{
    var config = new SqliteConfigService(NewConfigPath());
    await config.InitializeAsync();
    await config.SetAsync(ConfigKeys.CaptureExcludedSourceAppIds, "[\"c:\\\\apps\\\\secret.exe\"]");
    var gateway = new FakeSnapshotGateway { Next = Snapshot("secret") };
    var log = new CapturingLogger();
    using var coordinator = new ClipboardSnapshotCaptureCoordinator(
        new FakeClipboardMonitor(), gateway, new ClipboardClipService(new InMemoryClipStore()), config, log,
        new FakeSourceApplicationDetector(new ClipboardSourceApplication(@"C:\Apps\Secret.exe", "Secret", SourceApplicationPlatform.Windows)));

    await coordinator.StartAsync();
    await coordinator.ProcessCurrentClipboardAsync();

    Assert.True(gateway.LastOptions is null, "Excluded source must be skipped before clipboard formats are read.");
    Assert.True(log.Messages.Any(message => message.Contains("Secret", StringComparison.Ordinal)), "Source display name should be logged.");
}

static async Task SnapshotCoordinatorRecordsAndLogsDetectedSource()
{
    var config = new SqliteConfigService(NewConfigPath());
    var store = new InMemoryClipStore();
    var log = new CapturingLogger();
    var iconProvider = new FakeSourceApplicationIconProvider();
    using var coordinator = new ClipboardSnapshotCaptureCoordinator(
        new FakeClipboardMonitor(), new FakeSnapshotGateway { Next = Snapshot("from edge") }, new ClipboardClipService(store), config, log,
        new FakeSourceApplicationDetector(new ClipboardSourceApplication(@"C:\Apps\msedge.exe", "Microsoft Edge", SourceApplicationPlatform.Windows)),
        iconProvider);

    await coordinator.StartAsync();
    await coordinator.ProcessCurrentClipboardAsync();
    await coordinator.ProcessCurrentClipboardAsync();

    var clip = (await coordinator.LoadHistoryAsync()).Last();
    Assert.Equal(@"C:\Apps\msedge.exe", clip.SourceAppId);
    Assert.Equal(ClipboardSourceAttribution.ClipboardOwner, store.LastSavedSnapshot!.SourceAttribution);
    Assert.Equal(2, store.LastSavedSnapshot!.SourceApplicationIcons.Count);
    Assert.Equal(1, iconProvider.Calls);
    Assert.True(log.Messages.Any(message => message.Contains("Microsoft Edge", StringComparison.Ordinal)), "Captured-source logs should include the display name.");
}

static async Task SourceApplicationServicePersistsResolvedExclusionRules()
{
    var config = new SqliteConfigService(NewConfigPath());
    var store = new InMemoryClipStore();
    store.SourceIdByPublicId["edge-public"] = @"C:\Apps\msedge.exe";
    var service = new SourceApplicationService(store, config);

    await service.SetExcludedSourceApplicationsAsync(["edge-public"]);

    Assert.Equal("[\"C:\\\\Apps\\\\msedge.exe\"]", await config.GetAsync(ConfigKeys.CaptureExcludedSourceAppIds));
}

static ClipboardSnapshot Snapshot(string text)
    => new(
        [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, System.Text.Encoding.Unicode.GetBytes(text + '\0'))],
        DateTimeOffset.UtcNow);

static string NewConfigPath()
    => Path.Combine(Path.GetTempPath(), "SparkClipboard", "background-tests", Guid.NewGuid().ToString("N"), "config.db");

internal sealed class FakeClipboardMonitor : IClipboardMonitor
{
    public event EventHandler? ClipboardChanged;
    public bool IsRunning { get; private set; }
    public void Start() => IsRunning = true;
    public void Stop() => IsRunning = false;
    public void RaiseChanged() => ClipboardChanged?.Invoke(this, EventArgs.Empty);
    public void Dispose() => Stop();
}

internal sealed class FakeSnapshotGateway : IClipboardSnapshotGateway
{
    public ClipboardSnapshot? Next { get; set; }
    public bool IsSelfWrite { get; init; }
    public ClipboardCaptureOptions? LastOptions { get; private set; }

    public Task<ClipboardSnapshotReadResult> TryCaptureSnapshotAsync(ClipboardCaptureOptions options, CancellationToken cancellationToken = default)
    {
        LastOptions = options;
        return Task.FromResult(new ClipboardSnapshotReadResult(Next, IsSelfWrite));
    }

    public Task RestoreSnapshotAsync(ClipboardSnapshot snapshot, bool markAsSelfWrite = true, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}

internal sealed class ManualTimeProvider(DateTimeOffset initial) : TimeProvider
{
    private DateTimeOffset _now = initial;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan elapsed) => _now += elapsed;
}

internal sealed class FakeSourceApplicationDetector(ClipboardSourceApplication? source) : ISourceApplicationDetector
{
    public ClipboardSourceDetection DetectClipboardSource()
        => source is null ? ClipboardSourceDetection.Unknown : ClipboardSourceDetection.FromClipboardOwner(source);
}

internal sealed class FakeSourceApplicationIconProvider : ISourceApplicationIconProvider
{
    public int Calls { get; private set; }

    public IReadOnlyList<SourceApplicationIcon> ExtractIcons(ClipboardSourceApplication sourceApplication)
    {
        Calls++;
        return [new SourceApplicationIcon(16, new byte[] { 1 }), new SourceApplicationIcon(64, new byte[] { 2 })];
    }
}

internal sealed class InMemoryClipStore : IClipboardClipStore
{
    private readonly List<(ClipboardClip Clip, ClipboardSnapshot Snapshot)> _clips = [];
    public Dictionary<string, string> SourceIdByPublicId { get; } = new(StringComparer.Ordinal);
    public ClipboardSnapshot? LastSavedSnapshot { get; private set; }
    private readonly Dictionary<(FileIconCacheKind Kind, string Key, string Platform), FileIconCacheEntry> _fileIcons = [];

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<ClipboardClip?> GetByCrc32Async(uint crc32, CancellationToken cancellationToken = default)
        => Task.FromResult<ClipboardClip?>(_clips.Select(pair => pair.Clip).FirstOrDefault(clip => clip.Crc32 == crc32));
    public Task<ClipboardClip> SaveAsync(ClipboardSnapshot snapshot, uint crc32, CancellationToken cancellationToken = default)
    {
        var clip = new ClipboardClip
        {
            Id = _clips.Count + 1,
            CreatedAt = snapshot.CapturedAt,
            Description = snapshot.Description,
            Crc32 = crc32,
            LastPasteAt = snapshot.CapturedAt,
            SourceAppId = snapshot.SourceApplication?.Id,
            SourceAttribution = snapshot.SourceAttribution
        };
        _clips.Add((clip, snapshot));
        LastSavedSnapshot = snapshot;
        return Task.FromResult(clip);
    }
    public Task<ClipboardSnapshot?> LoadSnapshotAsync(long clipId, CancellationToken cancellationToken = default)
        => Task.FromResult<ClipboardSnapshot?>(_clips.FirstOrDefault(pair => pair.Clip.Id == clipId).Snapshot);
    public Task UpdateSnapshotAsync(long clipId, ClipboardSnapshot snapshot, uint crc32, CancellationToken cancellationToken = default)
    {
        var index = _clips.FindIndex(pair => pair.Clip.Id == clipId);
        if (index < 0) throw new InvalidOperationException();
        _clips[index] = (_clips[index].Clip with { Description = snapshot.Description, Crc32 = crc32 }, snapshot);
        return Task.CompletedTask;
    }
    public Task<IReadOnlyList<ClipboardClip>> ListAsync(int take, int skip = 0, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ClipboardClip>>(_clips.Select(pair => pair.Clip).Skip(skip).Take(take).ToArray());
    public Task<string?> ResolveSourceApplicationIdAsync(string publicId, CancellationToken cancellationToken = default)
        => Task.FromResult(SourceIdByPublicId.TryGetValue(publicId, out var sourceId) ? sourceId : null);
    public Task<int> PruneAsync(int maxClips, DateTimeOffset? expireBefore = null, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<bool> QueueDeletionAsync(long clipId, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task<int> ProcessPendingDeletionsAsync(int batchSize = 100, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<FileIconCacheEntry?> GetFileIconCacheEntryAsync(FileIconCacheKind kind, string cacheKey, string platform, CancellationToken cancellationToken = default)
    {
        _fileIcons.TryGetValue((kind, cacheKey, platform), out var entry);
        return Task.FromResult<FileIconCacheEntry?>(entry);
    }
    public Task UpsertFileIconCacheEntryAsync(FileIconCacheEntry entry, CancellationToken cancellationToken = default)
    {
        _fileIcons[(entry.Kind, entry.CacheKey, entry.Platform)] = entry;
        return Task.CompletedTask;
    }
    public Task<bool> IsFileIconResourceReferencedAsync(string fileName, CancellationToken cancellationToken = default)
        => Task.FromResult(_fileIcons.Values.Any(entry => entry.IconFileName == fileName));
}

internal sealed class RecordingFileIconProvider : IFileIconProvider
{
    public int Calls { get; private set; }
    public FileIconPng? TryExtractPng(string path, int sizePx)
    {
        Calls++;
        return new FileIconPng(sizePx, new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    }
}

internal sealed class MemoryFileIconResourceStore : IFileIconResourceStore
{
    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    public FileIconResourceReference? Store(ReadOnlyMemory<byte> pngBytes)
    {
        var name = Hash + ".png";
        _files.Add(name);
        return new FileIconResourceReference(name, Hash);
    }
    public bool Exists(string fileName) => _files.Contains(fileName);
    public bool Delete(string fileName) => _files.Remove(fileName);
}

internal sealed class CapturingLogger : ILogger<ClipboardSnapshotCaptureCoordinator>
{
    public List<string> Messages { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Messages.Add(formatter(state, exception));
}

internal static class Assert
{
    public static void False(bool condition, string message) => True(!condition, message);

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
