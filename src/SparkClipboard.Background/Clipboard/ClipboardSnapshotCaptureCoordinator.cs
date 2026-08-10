using System.Text.Json;
using System.Collections.Concurrent;
using SparkClipboard.Background.Config;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;
using SparkClipboard.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace SparkClipboard.Background.Clipboard;

/// <summary>Coordinates monitor events with raw multi-format clipboard capture.</summary>
public sealed class ClipboardSnapshotCaptureCoordinator : IDisposable
{
    private readonly IClipboardMonitor _monitor;
    private readonly IClipboardSnapshotGateway _clipboard;
    private readonly ClipboardClipService _clips;
    private readonly IConfigService _config;
    private readonly ILogger<ClipboardSnapshotCaptureCoordinator> _logger;
    private readonly ISourceApplicationDetector? _sourceDetector;
    private readonly ISourceApplicationIconProvider? _sourceIconProvider;
    private readonly TextSyncLoopProtection _textSyncLoopProtection;
    private readonly ConcurrentDictionary<string, IReadOnlyList<SourceApplicationIcon>> _sourceIconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private ClipboardCaptureOptions _captureOptions = new();
    private HashSet<string> _excludedSourceAppIds = new(StringComparer.OrdinalIgnoreCase);
    private bool _textSyncLoopProtectionEnabled;
    private bool _disposed;

    public ClipboardSnapshotCaptureCoordinator(
        IClipboardMonitor monitor,
        IClipboardSnapshotGateway clipboard,
        ClipboardClipService clips,
        IConfigService config,
        ILogger<ClipboardSnapshotCaptureCoordinator>? logger = null,
        ISourceApplicationDetector? sourceDetector = null,
        ISourceApplicationIconProvider? sourceIconProvider = null,
        TextSyncLoopProtection? textSyncLoopProtection = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _clips = clips ?? throw new ArgumentNullException(nameof(clips));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger ?? NullLogger<ClipboardSnapshotCaptureCoordinator>.Instance;
        _sourceDetector = sourceDetector;
        _sourceIconProvider = sourceIconProvider;
        _textSyncLoopProtection = textSyncLoopProtection ?? new TextSyncLoopProtection();
        _monitor.ClipboardChanged += OnClipboardChanged;
        _config.Changed += OnConfigChanged;
    }

    public event EventHandler<ClipboardClipCapturedEventArgs>? ClipCaptured;

    public bool IsPaused { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _config.InitializeAsync(cancellationToken);
        await _clips.InitializeAsync(cancellationToken);
        await ReloadConfigAsync(cancellationToken);
        if (!IsPaused)
        {
            _monitor.Start();
            _logger.LogInformation("Clipboard monitoring started with {FormatCount} configured formats and a {MaximumBytes} byte capture limit.", _captureOptions.EnabledFormatNames.Count, _captureOptions.MaximumTotalBytes);
        }
        else
        {
            _logger.LogInformation("Clipboard monitoring is disabled by configuration.");
        }
    }

    public void Pause()
    {
        IsPaused = true;
        _monitor.Stop();
        _logger.LogInformation("Clipboard monitoring paused.");
    }

    public void Resume()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IsPaused = false;
        if (!_monitor.IsRunning)
        {
            _monitor.Start();
        }
        _logger.LogInformation("Clipboard monitoring resumed.");
    }

    public async Task ProcessCurrentClipboardAsync(CancellationToken cancellationToken = default)
        => await ProcessClipboardAsync(_sourceDetector?.DetectClipboardSource() ?? ClipboardSourceDetection.Unknown, cancellationToken);

    private async Task ProcessClipboardAsync(
        ClipboardSourceDetection sourceDetection,
        CancellationToken cancellationToken = default)
    {
        if (IsPaused)
        {
            _logger.LogDebug("Ignored clipboard change because monitoring is paused.");
            return;
        }

        await _captureGate.WaitAsync(cancellationToken);
        try
        {
            var source = sourceDetection.Application;
            // Only an owner-derived source may decide that a capture is discarded.  In
            // particular, a foreground app must never cause a background writer to be filtered.
            if (sourceDetection.Attribution is ClipboardSourceAttribution.ClipboardOwner &&
                source is not null && _excludedSourceAppIds.Contains(source.Id))
            {
                _logger.LogInformation("Skipped clipboard capture from excluded source application {SourceApplication}.", source.DisplayName);
                return;
            }

            var result = await _clipboard.TryCaptureSnapshotAsync(_captureOptions, cancellationToken);
            if (result.IsSelfWrite || result.Snapshot is null)
            {
                _logger.LogDebug(result.IsSelfWrite
                    ? "Ignored clipboard change created by SparkClipboard."
                    : "Ignored clipboard change because no configured byte-readable format was captured.");
                return;
            }

            var sourceIcons = source is null ? [] : TryExtractSourceIcons(source);
            var snapshot = source is null
                ? result.Snapshot
                : new ClipboardSnapshot(
                    result.Snapshot.Formats,
                    result.Snapshot.CapturedAt,
                    sourceApplication: source,
                    sourceApplicationIcons: sourceIcons,
                    sourceAttribution: sourceDetection.Attribution);
            var rawCrc = Crc32ClipFingerprint.Compute(snapshot);
            if (_textSyncLoopProtectionEnabled)
            {
                var protection = _textSyncLoopProtection.Observe(snapshot, rawCrc);
                if (protection.IsSuppressed)
                {
                    _logger.LogWarning("Skipped clipboard capture due to text sync-loop protection. Fingerprint {Fingerprint}, suppressed count {SuppressedCount}.", protection.FingerprintPrefix, protection.SuppressedCount);
                    return;
                }
            }
            var clip = await _clips.CaptureAsync(snapshot, rawCrc, cancellationToken);
            _logger.LogInformation("Captured clip {ClipId} with {FormatCount} formats from {SourceApplication} ({SourceAttribution}) and preview {Preview}",
                clip.Id, snapshot.Formats.Count, source?.DisplayName ?? "unknown", snapshot.SourceAttribution, ToLogPreview(clip.Description));
            ClipCaptured?.Invoke(this, new ClipboardClipCapturedEventArgs(clip));
        }
        finally
        {
            _captureGate.Release();
        }
    }

    public async Task<IReadOnlyList<ClipboardClip>> LoadHistoryAsync(
        int take = 100,
        int skip = 0,
        CancellationToken cancellationToken = default)
        => await _clips.ListAsync(take, skip, cancellationToken);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _monitor.ClipboardChanged -= OnClipboardChanged;
        _config.Changed -= OnConfigChanged;
        _monitor.Dispose();
        _captureGate.Dispose();
        _disposed = true;
    }

    private async Task ReloadConfigAsync(CancellationToken cancellationToken = default)
    {
        var monitoringEnabled = bool.TryParse(
            await _config.GetAsync(ConfigKeys.ClipboardMonitoringEnabled, cancellationToken), out var enabled)
            && enabled;
        var formatJson = await _config.GetAsync(ConfigKeys.CaptureRawFormatNames, cancellationToken);
        var formatNames = JsonSerializer.Deserialize<string[]>(formatJson ?? string.Empty)
            ?? ClipboardFormatNames.DefaultCaptureFormats.ToArray();
        var maximumBytes = long.TryParse(
            await _config.GetAsync(ConfigKeys.CaptureRawMaximumTotalBytes, cancellationToken), out var parsedMaximum)
            ? parsedMaximum
            : 100L * 1024 * 1024;
        var excludedSourceJson = await _config.GetAsync(ConfigKeys.CaptureExcludedSourceAppIds, cancellationToken);
        var syncLoopProtectionEnabled = bool.TryParse(
            await _config.GetAsync(ConfigKeys.CaptureTextSyncLoopProtectionEnabled, cancellationToken), out var parsedSyncLoopProtection)
            && parsedSyncLoopProtection;
        try
        {
            _excludedSourceAppIds = JsonSerializer.Deserialize<string[]>(excludedSourceJson ?? "[]")?
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
                ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException ex)
        {
            _excludedSourceAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _logger.LogWarning(ex, "Invalid excluded source application configuration; no source applications are excluded.");
        }

        _captureOptions = new ClipboardCaptureOptions
        {
            EnabledFormatNames = formatNames,
            MaximumTotalBytes = maximumBytes
        };
        _captureOptions.Validate();
        if (_textSyncLoopProtectionEnabled != syncLoopProtectionEnabled)
        {
            _textSyncLoopProtection.Clear();
            _textSyncLoopProtectionEnabled = syncLoopProtectionEnabled;
            _logger.LogInformation("Text sync-loop protection {State}.", syncLoopProtectionEnabled ? "enabled" : "disabled");
        }

        if (monitoringEnabled && IsPaused)
        {
            Resume();
        }
        else if (!monitoringEnabled && !IsPaused)
        {
            Pause();
        }
    }

    private void OnClipboardChanged(object? sender, EventArgs e)
    {
        // Capture the clipboard owner on the window-message thread. Waiting until the
        // background clipboard read runs could observe a later owner or no owner at all.
        var source = _sourceDetector?.DetectClipboardSource() ?? ClipboardSourceDetection.Unknown;
        _ = Task.Run(async () =>
        {
            try
            {
                await ProcessClipboardAsync(source);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Clipboard change processing failed.");
            }
        });
    }

    private void OnConfigChanged(object? sender, ConfigEntry entry)
    {
        _logger.LogDebug("Reloading clipboard configuration after {ConfigKey} changed.", entry.Key);
        _ = ReloadConfigAsync();
    }

    private static string ToLogPreview(string description)
    {
        var normalized = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized.Length <= 160 ? normalized : normalized[..160];
    }

    private IReadOnlyList<SourceApplicationIcon> TryExtractSourceIcons(ClipboardSourceApplication source)
    {
        if (_sourceIconProvider is null)
        {
            return [];
        }

        return _sourceIconCache.GetOrAdd(source.Id, _ => ExtractSourceIcons(source));
    }

    private IReadOnlyList<SourceApplicationIcon> ExtractSourceIcons(ClipboardSourceApplication source)
    {
        try
        {
            var icons = _sourceIconProvider!.ExtractIcons(source);
            _logger.LogDebug("Prepared {IconCount} source icons for {SourceApplication}.", icons.Count, source.DisplayName);
            return icons;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not extract icons for source application {SourceApplication}.", source.DisplayName);
            return [];
        }
    }
}

public sealed class ClipboardClipCapturedEventArgs(ClipboardClip clip) : EventArgs
{
    public ClipboardClip Clip { get; } = clip;
}
