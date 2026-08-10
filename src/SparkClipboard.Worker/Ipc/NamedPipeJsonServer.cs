using System.IO.Pipes;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SparkClipboard.Background.Config;
using SparkClipboard.Background.Files;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Worker.Ipc;

internal sealed class NamedPipeJsonServer(WorkerIpcOptions options, IClipboardHistoryQueryService history, IWorkerClipActionService actions, IWorkerPngResourceReader resources, FileIconResolver? fileIcons, ILogger<NamedPipeJsonServer> logger, IAppearanceConfigurationService? appearance = null, IClipboardNavigationConfigurationService? navigation = null, IInputConfigurationService? input = null, IClipboardPresentationConfigurationService? presentation = null, IConfigService? config = null) : IDisposable
{
    private const int MaximumFrameBytes = 1024 * 1024;
    private static readonly TimeSpan EventWriteTimeout = TimeSpan.FromSeconds(1);
    private readonly WorkerIpcOptions _options = options;
    private readonly IClipboardHistoryQueryService _history = history;
    private readonly IWorkerClipActionService _actions = actions;
    private readonly IWorkerPngResourceReader _resources = resources;
    private readonly FileIconResolver? _fileIcons = fileIcons;
    private readonly ILogger<NamedPipeJsonServer> _logger = logger;
    private readonly IAppearanceConfigurationService? _appearance = appearance;
    private readonly IClipboardNavigationConfigurationService? _navigation = navigation;
    private readonly IInputConfigurationService? _input = input;
    private readonly IClipboardPresentationConfigurationService? _presentation = presentation;
    private readonly IConfigService? _config = config;
    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private long _eventSequence;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
    private CancellationTokenSource? _stopping;
    private Task? _acceptLoop;
    private readonly ConcurrentDictionary<Guid, PipeClient> _clients = [];

    public void Start(CancellationToken cancellationToken)
    {
        if (_acceptLoop is not null) throw new InvalidOperationException("Named pipe server is already started.");
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_config is not null) _config.Changed += OnConfigChanged;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_stopping.Token), CancellationToken.None);
        _logger.LogInformation("Worker IPC listening on \\\\.\\pipe\\{PipeName}.", _options.PipeName);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var pipe = new NamedPipeServerStream(_options.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                using (cancellationToken.Register(static state => ((NamedPipeServerStream)state!).Dispose(), pipe))
                {
                    await pipe.WaitForConnectionAsync(cancellationToken);
                }
                _ = HandleConnectionAsync(pipe, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Worker IPC accept loop failed.");
            }
        }
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        await using var ownedPipe = pipe;
        var client = new PipeClient(ownedPipe);
        var clientId = Guid.NewGuid();
        _clients.TryAdd(clientId, client);
        try { await HandleClientAsync(client, cancellationToken); }
        finally
        {
            _clients.TryRemove(clientId, out _);
            client.Dispose();
        }
    }

    private async Task HandleClientAsync(PipeClient client, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            JsonDocument document;
            try { document = await ReadFrameAsync(client.Stream, cancellationToken); }
            catch (EndOfStreamException) { return; }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                await WriteErrorAsync(client, null, "INVALID_REQUEST", ex.Message, cancellationToken);
                return;
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    await WriteErrorAsync(client, null, "INVALID_REQUEST", "Request must be a JSON object.", cancellationToken);
                    return;
                }
                var requestId = root.TryGetProperty("requestId", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
                try
                {
                    if (root.TryGetProperty("version", out var version) == false || version.GetInt32() != 1) throw new ArgumentException("Unsupported protocol version.");
                    if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 128) throw new ArgumentException("requestId is required and must be at most 128 characters.");
                    if (!root.TryGetProperty("method", out var methodProperty) || methodProperty.ValueKind != JsonValueKind.String) throw new ArgumentException("method is required.");
                    var parameters = root.TryGetProperty("params", out var paramsProperty) ? paramsProperty : default;
                    var result = await DispatchAsync(methodProperty.GetString()!, parameters, cancellationToken);
                    await WriteSuccessAsync(client, requestId, result, cancellationToken);
                }
                catch (KeyNotFoundException) { await WriteErrorAsync(client, requestId, "NOT_FOUND", "Clip was not found.", cancellationToken); }
                catch (ArgumentException ex) { await WriteErrorAsync(client, requestId, "INVALID_REQUEST", ex.Message, cancellationToken); }
                catch (InvalidOperationException ex) when (string.Equals(ex.Message, "SNAPSHOT_EXPIRED", StringComparison.Ordinal)) { await WriteErrorAsync(client, requestId, "SNAPSHOT_EXPIRED", "History changed; restart from the first page.", cancellationToken); }
                catch (PipeMethodException ex) { await WriteErrorAsync(client, requestId, ex.Code, ex.Message, cancellationToken); }
                catch (NavigationConfigurationException ex) { await WriteErrorAsync(client, requestId, "CONFIGURATION_INVALID", ex.Message, cancellationToken); }
                catch (InputConfigurationException ex) { await WriteErrorAsync(client, requestId, "CONFIGURATION_INVALID", ex.Message, cancellationToken); }
                catch (PresentationConfigurationException ex) { await WriteErrorAsync(client, requestId, "CONFIGURATION_INVALID", ex.Message, cancellationToken); }
                catch (WorkerCapabilityException) { await WriteErrorAsync(client, requestId, "CAPABILITY_NOT_AVAILABLE", "This action is not available for the clip.", cancellationToken); }
                catch (WorkerFileMissingException) { await WriteErrorAsync(client, requestId, "FILE_MISSING", "The original file location is no longer available.", cancellationToken); }
                catch (WorkerResourceTooLargeException) { await WriteErrorAsync(client, requestId, "RESOURCE_TOO_LARGE", "The PNG resource exceeds its communication size limit.", cancellationToken); }
                catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6) { await WriteErrorAsync(client, requestId, "DATABASE_BUSY", "The clipboard database is busy.", cancellationToken); }
                catch (Win32Exception) { await WriteErrorAsync(client, requestId, "CLIPBOARD_BUSY", "The Windows clipboard is busy.", cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    await WriteErrorAsync(client, requestId, "WORKER_STOPPING", "The Worker is stopping.", CancellationToken.None);
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Worker IPC request {RequestId} failed.", requestId);
                    await WriteErrorAsync(client, requestId, "INTERNAL_ERROR", "Worker request failed.", cancellationToken);
                }
            }
        }
    }

    private async Task<object> DispatchAsync(string method, JsonElement parameters, CancellationToken cancellationToken)
    {
        return method switch
        {
            "ping" => new { protocolVersion = 1, workerInstanceId = _instanceId },
            "get_navigation_bindings" => await Navigation().GetBindingsAsync(cancellationToken),
            "get_input_bindings" => await Input().GetBindingsAsync(cancellationToken),
            "get_clipboard_presentation_preferences" => await Presentation().GetPreferencesAsync(cancellationToken),
            "set_clipboard_presentation_position_mode" => await Presentation().SetPositionModeAsync(ReadString(parameters, "positionMode"), cancellationToken),
            "set_clipboard_last_closed_placement" => await SetLastClosedPlacementAsync(parameters, cancellationToken),
            "list_clipboard_history" => await _history.ListHistoryAsync(Deserialize<ClipListRequest>(parameters), cancellationToken),
            "list_clipboard_favorites" => await _history.ListFavoritesAsync(Deserialize<ClipListRequest>(parameters), cancellationToken),
            "get_clip_item" => new { item = await _history.GetItemAsync(ReadId(parameters), cancellationToken) },
            "set_clip_favorite" => await SetFavoriteAsync(ReadId(parameters), ReadBoolean(parameters, "value"), cancellationToken),
            "set_clip_pinned" => await SetPinnedAsync(ReadId(parameters), ReadBoolean(parameters, "value"), cancellationToken),
            "delete_clip" => await DeleteAsync(ReadId(parameters), cancellationToken),
            "paste_clip" => await EmptyAsync(_actions.PasteAsync(ReadId(parameters), cancellationToken)),
            "write_plain_text" => await EmptyAsync(_actions.WritePlainTextAsync(ReadString(parameters, "text"), cancellationToken)),
            "copy_clip_as_plain_text" => await EmptyAsync(_actions.CopyAsPlainTextAsync(ReadId(parameters), cancellationToken)),
            "open_clip_link" => await EmptyAsync(_actions.OpenLinkAsync(ReadId(parameters), cancellationToken)),
            "search_clip_web" => await EmptyAsync(_actions.SearchWebAsync(ReadId(parameters), cancellationToken)),
            "reveal_clip_original" => await EmptyAsync(_actions.RevealOriginalAsync(ReadId(parameters), cancellationToken)),
            "read_resource" => await ReadResourceAsync(parameters, cancellationToken),
            "get_clip_file_entry_icon" => await GetClipFileEntryIconAsync(parameters, cancellationToken),
            "get_appearance_text_font" => new { fontFamily = await Appearance().GetTextFontAsync(cancellationToken) },
            "set_appearance_text_font" => new { fontFamily = await Appearance().SetTextFontAsync(ReadString(parameters, "fontFamily"), cancellationToken) },
            "reset_appearance_text_font" => new { fontFamily = await Appearance().ResetTextFontAsync(cancellationToken) },
            _ => throw new PipeMethodException("UNKNOWN_METHOD", $"Unknown Worker method '{method}'.")
        };
    }

    private async Task<object> SetFavoriteAsync(string id, bool value, CancellationToken cancellationToken)
    {
        var item = await _history.SetFavoriteAsync(id, value, cancellationToken);
        await PublishAsync("clip.updated", new { id = item.Id }, cancellationToken);
        return new { item };
    }

    private async Task<object> SetPinnedAsync(string id, bool value, CancellationToken cancellationToken)
    {
        var item = await _history.SetPinnedAsync(id, value, cancellationToken);
        await PublishAsync("clip.updated", new { id = item.Id }, cancellationToken);
        return new { item };
    }

    private async Task<object> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        var deleted = await _history.DeleteAsync(id, cancellationToken);
        await PublishAsync("clip.deleted", new { id = deleted.Id }, cancellationToken);
        return deleted;
    }

    private static async Task<object> EmptyAsync(Task action)
    {
        await action;
        return new { };
    }

    private async Task<object> ReadResourceAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        var key = parameters.TryGetProperty("key", out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } parsed
            ? parsed
            : throw new ArgumentException("params.key is required.");
        var resource = await _resources.ReadAsync(key, cancellationToken) ?? throw new PipeMethodException("RESOURCE_NOT_FOUND", "The requested resource does not exist.");
        return new { key = resource.Key, mimeType = resource.MimeType, dataBase64 = resource.DataBase64 };
    }

    private async Task<object> GetClipFileEntryIconAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        var clipId = parameters.TryGetProperty("clipId", out var clip) && clip.ValueKind == JsonValueKind.String && long.TryParse(clip.GetString(), out var parsedClipId) && parsedClipId > 0
            ? parsedClipId
            : throw new ArgumentException("params.clipId is required.");
        var entryId = ReadString(parameters, "entryId");
        var result = await FileIcons().ResolveAsync(clipId, entryId, cancellationToken);
        return new
        {
            entryId = result.EntryId,
            exists = result.Exists,
            icon = result.IconKey is null ? null : new { key = result.IconKey, version = result.IconVersion }
        };
    }

    private async Task<object> SetLastClosedPlacementAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        var placement = parameters.ValueKind == JsonValueKind.Undefined
            ? null
            : parameters.Deserialize<ClipboardPlacementDto>(_json);
        if (placement is null)
        {
            throw new ArgumentException("params must contain a valid placement object.");
        }
        await Presentation().SetLastClosedPlacementAsync(placement, cancellationToken);
        return new { };
    }

    private T Deserialize<T>(JsonElement parameters) where T : new()
        => parameters.ValueKind == JsonValueKind.Undefined ? new T() : parameters.Deserialize<T>(_json) ?? throw new ArgumentException("params is invalid.");

    private static string ReadId(JsonElement parameters)
        => parameters.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString()! : throw new ArgumentException("params.id is required.");

    private static bool ReadBoolean(JsonElement parameters, string name)
        => parameters.TryGetProperty(name, out var value) && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False) ? value.GetBoolean() : throw new ArgumentException($"params.{name} is required.");

    private static string ReadString(JsonElement parameters, string name)
        => parameters.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } parsed
            ? parsed
            : throw new ArgumentException($"params.{name} is required.");

    private IAppearanceConfigurationService Appearance()
        => _appearance ?? throw new PipeMethodException("NOT_READY", "Appearance configuration is not available.");

    private IClipboardNavigationConfigurationService Navigation()
        => _navigation ?? throw new PipeMethodException("NOT_READY", "Navigation configuration is not available.");

    private IInputConfigurationService Input()
        => _input ?? throw new PipeMethodException("NOT_READY", "Input configuration is not available.");

    private IClipboardPresentationConfigurationService Presentation()
        => _presentation ?? throw new PipeMethodException("NOT_READY", "Clipboard presentation configuration is not available.");

    private FileIconResolver FileIcons()
        => _fileIcons ?? throw new PipeMethodException("NOT_READY", "File icon resolution is not available.");

    private async Task<JsonDocument> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        var prefix = new byte[sizeof(uint)];
        await stream.ReadExactlyAsync(prefix, cancellationToken);
        var length = BitConverter.ToUInt32(prefix, 0);
        if (length > MaximumFrameBytes) throw new InvalidDataException("Worker frame exceeds the 1 MiB protocol limit.");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, cancellationToken);
        return JsonDocument.Parse(payload);
    }

    private Task WriteSuccessAsync(PipeClient client, string requestId, object result, CancellationToken cancellationToken)
        => client.WriteAsync(new { version = 1, requestId, ok = true, result }, _json, cancellationToken);

    private Task WriteErrorAsync(PipeClient client, string? requestId, string code, string message, CancellationToken cancellationToken)
        => client.WriteAsync(new { version = 1, requestId, ok = false, error = new { code, message } }, _json, cancellationToken);

    public async Task PublishAsync(string eventName, object payload, CancellationToken cancellationToken = default)
    {
        var eventMessage = new
        {
            version = 1,
            type = "event",
            workerInstanceId = _instanceId,
            eventSequence = Interlocked.Increment(ref _eventSequence),
            @event = eventName,
            payload
        };
        foreach (var (clientId, client) in _clients)
        {
            using var writeCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            writeCancellation.CancelAfter(EventWriteTimeout);
            try { await client.WriteAsync(eventMessage, _json, writeCancellation.Token); }
            catch (IOException) { _clients.TryRemove(clientId, out _); client.Dispose(); }
            catch (ObjectDisposedException) { _clients.TryRemove(clientId, out _); client.Dispose(); }
            catch (OperationCanceledException) { _clients.TryRemove(clientId, out _); client.Dispose(); }
        }
    }

    /// <summary>
    /// Publishes the committed-clip event with a safe list-card DTO so the UI can
    /// upsert immediately without re-querying the whole first page. The event is
    /// best-effort: a failed publish must never break the capture pipeline.
    /// </summary>
    public async Task PublishCommittedAsync(string id, CancellationToken cancellationToken = default)
    {
        try
        {
            var item = await _history.GetItemAsync(id, cancellationToken);
            await PublishAsync("clip.committed", new
            {
                changeVersion = Interlocked.Read(ref _eventSequence),
                commit = "insert",
                item
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not publish committed clip {ClipId}; the UI will fall back to a list refresh.", id);
        }
    }

    private void OnConfigChanged(object? sender, ConfigEntry entry)
    {
        _ = PublishConfigChangedAsync(entry);
    }

    private async Task PublishConfigChangedAsync(ConfigEntry entry)
    {
        try
        {
            await PublishAsync("config.changed", new { group = entry.Group, key = entry.Key });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not publish committed configuration change for {ConfigKey}.", entry.Key);
        }
    }

    public void Dispose()
    {
        if (_config is not null) _config.Changed -= OnConfigChanged;
        _stopping?.Cancel();
        try { _acceptLoop?.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        _stopping?.Dispose();
    }

    private sealed class PipeMethodException(string code, string message) : Exception(message)
    {
        public string Code { get; } = code;
    }

    private sealed class PipeClient(Stream stream) : IDisposable
    {
        private const int MaxBytes = MaximumFrameBytes;
        private readonly SemaphoreSlim _writeGate = new(1, 1);
        public Stream Stream { get; } = stream;

        public async Task WriteAsync(object value, JsonSerializerOptions json, CancellationToken cancellationToken)
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(value, json);
            if (payload.Length > MaxBytes) throw new InvalidDataException("Worker response exceeds the 1 MiB protocol limit.");
            await _writeGate.WaitAsync(cancellationToken);
            try
            {
                await Stream.WriteAsync(BitConverter.GetBytes(payload.Length), cancellationToken);
                await Stream.WriteAsync(payload, cancellationToken);
                // Named pipes make each write visible to the peer immediately. FlushAsync waits for the
                // peer to consume buffered bytes, which would let a slow event subscriber block Worker I/O.
            }
            finally { _writeGate.Release(); }
        }

        public void Dispose() => Stream.Dispose();
    }
}
