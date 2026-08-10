using System.Text.Json;
using SparkClipboard.Core.History;

namespace SparkClipboard.Background.Config;

/// <summary>
/// Keeps the presentation order in memory and refreshes it after its single config value changes.
/// It changes only card selection; the original multi-format clipboard payload is never rewritten.
/// </summary>
public sealed class ConfigClipboardPresentationPolicy : IClipboardPresentationPolicy, IDisposable
{
    private readonly IConfigService _config;
    private readonly OrderedClipboardPresentationPolicy _inner = new();
    private bool _disposed;

    public ConfigClipboardPresentationPolicy(IConfigService config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _inner.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        _config.Changed += OnConfigChanged;
    }

    public event EventHandler? Changed;

    public ClipboardPresentation Select(IReadOnlyList<SparkClipboard.Core.Clipboard.ClipboardFormatPayload> formats)
        => _inner.Select(formats);

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _config.InitializeAsync(cancellationToken);
        await ReloadAsync(cancellationToken);
    }

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        var rawValue = await _config.GetAsync(ConfigKeys.DisplayPrimaryFormatOrder, cancellationToken);
        try
        {
            var order = JsonSerializer.Deserialize<string[]>(rawValue ?? string.Empty);
            _inner.SetFormatOrder(order);
        }
        catch (JsonException)
        {
            _inner.SetFormatOrder(OrderedClipboardPresentationPolicy.DefaultFormatOrder);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _config.Changed -= OnConfigChanged;
        _disposed = true;
    }

    private void OnConfigChanged(object? sender, ConfigEntry entry)
    {
        if (!string.Equals(entry.Key, ConfigKeys.DisplayPrimaryFormatOrder, StringComparison.Ordinal)) return;
        _ = ReloadAsync();
    }
}
