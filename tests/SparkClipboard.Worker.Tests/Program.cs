using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using SparkClipboard.Background.Config;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;
using SparkClipboard.Core.Services;
using SparkClipboard.Storage;
using SparkClipboard.Worker.Ipc;

var tests = new (string Name, Func<Task> Run)[]
{
    ("serves the versioned ping envelope over a real named pipe", ServesPingEnvelope),
    ("returns public protocol errors with the original request ID", ReturnsProtocolError),
    ("broadcasts ordered v1 event envelopes over a subscriber pipe", BroadcastsEventEnvelope),
    ("drops a slow event subscriber instead of blocking the Worker", DropsSlowSubscriber),
    ("serves appearance font configuration over the Worker pipe", ServesAppearanceFontConfiguration),
    ("creates a safe PNG thumbnail from an Excel-style DIB", CreatesThumbnailFromDib),
    ("maps a real SQLite lock to DATABASE_BUSY", MapsRealSqliteContention),
    ("maps clipboard contention to the public error code", MapsClipboardContention)
};

var failed = 0;
foreach (var test in tests)
{
    Console.WriteLine($"RUN {test.Name}");
    try { await test.Run(); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {test.Name}"); Console.WriteLine(ex); }
}
Console.WriteLine($"\n{tests.Length - failed}/{tests.Length} tests passed.");
return failed == 0 ? 0 : 1;

static async Task ServesPingEnvelope()
{
    await using var fixture = await PipeFixture.StartAsync();
    await using var client = await fixture.ConnectAsync();

    await client.SendAsync("ping-1", "ping", new { });
    using var response = await client.ReadAsync();

    Assert.Equal(1, response.RootElement.GetProperty("version").GetInt32());
    Assert.True(response.RootElement.GetProperty("ok").GetBoolean(), "Ping must succeed.");
    Assert.Equal("ping-1", response.RootElement.GetProperty("requestId").GetString());
    var result = response.RootElement.GetProperty("result");
    Assert.Equal(1, result.GetProperty("protocolVersion").GetInt32());
    Assert.True(result.GetProperty("workerInstanceId").GetString() is { Length: 32 }, "Ping must identify the Worker instance.");
}

static async Task ReturnsProtocolError()
{
    await using var fixture = await PipeFixture.StartAsync();
    await using var client = await fixture.ConnectAsync();

    await client.SendAsync("unknown-1", "not_a_worker_method", new { });
    using var response = await client.ReadAsync();

    Assert.False(response.RootElement.GetProperty("ok").GetBoolean(), "Unknown methods must fail.");
    Assert.Equal("unknown-1", response.RootElement.GetProperty("requestId").GetString());
    Assert.Equal("UNKNOWN_METHOD", response.RootElement.GetProperty("error").GetProperty("code").GetString());
}

static async Task BroadcastsEventEnvelope()
{
    await using var fixture = await PipeFixture.StartAsync();
    await using var client = await fixture.ConnectAsync();
    await client.SendAsync("subscription-ping", "ping", new { });
    using var ping = await client.ReadAsync();
    var instanceId = ping.RootElement.GetProperty("result").GetProperty("workerInstanceId").GetString();

    var firstRead = client.ReadAsync();
    await fixture.Server.PublishAsync("clip.updated", new { id = "42" });
    using var first = await firstRead;
    var secondRead = client.ReadAsync();
    await fixture.Server.PublishAsync("clip.deleted", new { id = "42" });
    using var second = await secondRead;

    Assert.Equal(1, first.RootElement.GetProperty("version").GetInt32());
    Assert.Equal("event", first.RootElement.GetProperty("type").GetString());
    Assert.Equal(instanceId, first.RootElement.GetProperty("workerInstanceId").GetString());
    Assert.Equal("clip.updated", first.RootElement.GetProperty("event").GetString());
    Assert.Equal("42", first.RootElement.GetProperty("payload").GetProperty("id").GetString());
    Assert.Equal(first.RootElement.GetProperty("eventSequence").GetInt64() + 1, second.RootElement.GetProperty("eventSequence").GetInt64());
}

static async Task DropsSlowSubscriber()
{
    await using var fixture = await PipeFixture.StartAsync();
    await using var client = await fixture.ConnectAsync();
    await client.SendAsync("slow-subscriber-ping", "ping", new { });
    using var ping = await client.ReadAsync();

    var stopwatch = Stopwatch.StartNew();
    await fixture.Server.PublishAsync("clipboard.changed", new { id = "42" });
    stopwatch.Stop();

    Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), "A subscriber that stops reading must be disconnected within the event write timeout.");
}

static async Task ServesAppearanceFontConfiguration()
{
    var root = Path.Combine(Path.GetTempPath(), "SparkClipboard", "worker-tests", Guid.NewGuid().ToString("N"));
    try
    {
        var appearance = new AppearanceConfigurationService(new SqliteConfigService(Path.Combine(root, "config.db")));
        await using var fixture = await PipeFixture.StartAsync(appearance: appearance);
        await using var client = await fixture.ConnectAsync();

        await client.SendAsync("font-get", "get_appearance_text_font", new { });
        using var initial = await client.ReadAsync();
        Assert.Equal("Microsoft YaHei UI", initial.RootElement.GetProperty("result").GetProperty("fontFamily").GetString());

        await client.SendAsync("font-set", "set_appearance_text_font", new { fontFamily = "Segoe UI Variable" });
        using var updated = await client.ReadAsync();
        Assert.Equal("Segoe UI Variable", updated.RootElement.GetProperty("result").GetProperty("fontFamily").GetString());

        await client.SendAsync("font-reset", "reset_appearance_text_font", new { });
        using var reset = await client.ReadAsync();
        Assert.Equal("Microsoft YaHei UI", reset.RootElement.GetProperty("result").GetProperty("fontFamily").GetString());
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

static async Task MapsRealSqliteContention()
{
    var root = Path.Combine(Path.GetTempPath(), "SparkClipboard", "worker-tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var databasePath = Path.Combine(root, "clipboard.db");
        var store = new DittoClipboardStore(new SqliteStorageOptions
        {
            DatabasePath = databasePath,
            ResourceDirectory = Path.Combine(root, "resources"),
            BusyTimeout = TimeSpan.FromMilliseconds(100)
        });
        await store.InitializeAsync();
        var snapshot = new ClipboardSnapshot(
            [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes("busy\0"))],
            DateTimeOffset.UtcNow);
        var saved = await store.SaveAsync(snapshot, Crc32ClipFingerprint.Compute(snapshot));

        await using (var blocker = new SqliteConnection($"Data Source={databasePath};Mode=ReadWrite"))
        {
            await blocker.OpenAsync();
            await using var beginExclusive = blocker.CreateCommand();
            beginExclusive.CommandText = "BEGIN EXCLUSIVE;";
            await beginExclusive.ExecuteNonQueryAsync();

            await using (var fixture = await PipeFixture.StartAsync(new ClipboardHistoryQueryService(store)))
            await using (var client = await fixture.ConnectAsync())
            {
                await client.SendAsync("database-busy", "set_clip_favorite", new { id = saved.Id.ToString(), value = true });
                using var response = await client.ReadAsync();
                Assert.Equal("DATABASE_BUSY", response.RootElement.GetProperty("error").GetProperty("code").GetString());
            }
        }
    }
    finally
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

static async Task MapsClipboardContention()
{
    await using var fixture = await PipeFixture.StartAsync(new UnusedHistory(), new ThrowingActions());
    await using var client = await fixture.ConnectAsync();

    await client.SendAsync("clipboard-busy", "paste_clip", new { id = "42" });
    using var clipboardResponse = await client.ReadAsync();
    Assert.Equal("CLIPBOARD_BUSY", clipboardResponse.RootElement.GetProperty("error").GetProperty("code").GetString());
}

static async Task CreatesThumbnailFromDib()
{
    var resourceDirectory = Path.Combine(Path.GetTempPath(), "SparkClipboard", "worker-tests", Guid.NewGuid().ToString("N"));
    try
    {
        var service = new WorkerClipboardResourceService(resourceDirectory);
        var dib = Create24BitDib(width: 2, height: 2);
        var imageFormat = new ClipboardFormatPayload(0, ClipboardFormatNames.Dib, dib);

        var preview = service.DescribeImage(42, imageFormat);
        Assert.Equal(2, preview.Width);
        Assert.Equal(2, preview.Height);
        Assert.Equal((long)dib.Length, preview.RawByteSize);
        Assert.True(preview.ThumbnailKey is not null, "A valid CF_DIB must produce a Worker-controlled thumbnail key.");

        var resource = await service.ReadAsync(preview.ThumbnailKey!, CancellationToken.None);
        Assert.True(resource is not null, "The generated thumbnail must be readable through the controlled resource endpoint.");
        Assert.True(Convert.FromBase64String(resource!.DataBase64).AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "The thumbnail resource must be PNG.");
    }
    finally
    {
        if (Directory.Exists(resourceDirectory)) Directory.Delete(resourceDirectory, recursive: true);
    }
}

static byte[] Create24BitDib(int width, int height)
{
    var stride = ((width * 3) + 3) & ~3;
    var dib = new byte[40 + stride * height];
    BitConverter.GetBytes(40).CopyTo(dib, 0);
    BitConverter.GetBytes(width).CopyTo(dib, 4);
    BitConverter.GetBytes(height).CopyTo(dib, 8);
    BitConverter.GetBytes((short)1).CopyTo(dib, 12);
    BitConverter.GetBytes((short)24).CopyTo(dib, 14);
    BitConverter.GetBytes(stride * height).CopyTo(dib, 20);
    for (var offset = 40; offset < dib.Length; offset += 3) dib[offset] = 255;
    return dib;
}

internal sealed class PipeFixture : IAsyncDisposable
{
    private readonly CancellationTokenSource _shutdown = new();
    private readonly string _resourceDirectory;

    private PipeFixture(NamedPipeJsonServer server, string pipeName, string resourceDirectory)
    {
        Server = server;
        PipeName = pipeName;
        _resourceDirectory = resourceDirectory;
    }

    public NamedPipeJsonServer Server { get; }
    public string PipeName { get; }

    public static Task<PipeFixture> StartAsync(IClipboardHistoryQueryService? history = null, IWorkerClipActionService? actions = null, IAppearanceConfigurationService? appearance = null)
    {
        var pipeName = $"SparkClipboard.Worker.Tests.{Guid.NewGuid():N}";
        var resourceDirectory = Path.Combine(Path.GetTempPath(), "SparkClipboard", "worker-tests", Guid.NewGuid().ToString("N"));
        var server = new NamedPipeJsonServer(
            new WorkerIpcOptions(pipeName, null),
            history ?? new UnusedHistory(),
            actions ?? new UnusedActions(),
            new WorkerClipboardResourceService(resourceDirectory),
            null!,
            NullLogger<NamedPipeJsonServer>.Instance,
            appearance);
        server.Start(CancellationToken.None);
        return Task.FromResult(new PipeFixture(server, pipeName, resourceDirectory));
    }

    public async Task<PipeTestClient> ConnectAsync()
    {
        var stream = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await stream.ConnectAsync(2_000);
        return new PipeTestClient(stream);
    }

    public ValueTask DisposeAsync()
    {
        Server.Dispose();
        _shutdown.Dispose();
        if (Directory.Exists(_resourceDirectory)) Directory.Delete(_resourceDirectory, recursive: true);
        return ValueTask.CompletedTask;
    }
}

internal sealed class PipeTestClient(NamedPipeClientStream stream) : IAsyncDisposable
{
    public async Task SendAsync(string requestId, string method, object parameters)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, requestId, method, @params = parameters });
        await stream.WriteAsync(BitConverter.GetBytes(payload.Length));
        await stream.WriteAsync(payload);
        await stream.FlushAsync();
    }

    public async Task<JsonDocument> ReadAsync()
    {
        var prefix = new byte[sizeof(uint)];
        await stream.ReadExactlyAsync(prefix);
        var payload = new byte[BitConverter.ToUInt32(prefix)];
        await stream.ReadExactlyAsync(payload);
        return JsonDocument.Parse(payload);
    }

    public ValueTask DisposeAsync() => stream.DisposeAsync();
}

internal class UnusedHistory : IClipboardHistoryQueryService
{
    public virtual Task<ClipListPage> ListHistoryAsync(ClipListRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<ClipListPage> ListFavoritesAsync(ClipListRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<ClipListItem> GetItemAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<ClipListItem> SetFavoriteAsync(string id, bool value, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<ClipListItem> SetPinnedAsync(string id, bool value, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<ClipDeleteResult> DeleteAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal class UnusedActions : IWorkerClipActionService
{
    public virtual Task PasteAsync(string id, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task CopyAsPlainTextAsync(string id, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task OpenLinkAsync(string id, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task SearchWebAsync(string id, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task RevealOriginalAsync(string id, CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class ThrowingActions : UnusedActions
{
    public override Task PasteAsync(string id, CancellationToken cancellationToken)
        => Task.FromException(new Win32Exception("clipboard is busy"));
}

internal static class Assert
{
    public static void True(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    public static void False(bool value, string message) => True(!value, message);

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}
