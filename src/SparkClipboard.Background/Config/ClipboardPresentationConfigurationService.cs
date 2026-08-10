using System.Text.Json;

namespace SparkClipboard.Background.Config;

/// <summary>
/// Owns persisted window-presentation preferences for the clipboard panel:
/// the anchor strategy and the last validated closed placement. The native
/// host resolves actual screen coordinates; this service only stores facts.
/// </summary>
public interface IClipboardPresentationConfigurationService
{
    Task<ClipboardPresentationPreferences> GetPreferencesAsync(CancellationToken cancellationToken = default);
    Task<ClipboardPresentationPreferences> SetPositionModeAsync(string positionMode, CancellationToken cancellationToken = default);
    Task SetLastClosedPlacementAsync(ClipboardPlacementDto placement, CancellationToken cancellationToken = default);
}

public sealed record ClipboardPresentationPreferences(string PositionMode, ClipboardPlacementDto? LastClosedPlacement);

public sealed record ClipboardPlacementDto(string MonitorId, int X, int Y, int Width, int Height, int Dpi);

public sealed class ClipboardPresentationConfigurationService(IConfigService config) : IClipboardPresentationConfigurationService
{
    public const string DefaultPositionMode = "caret";
    private static readonly string[] SupportedPositionModes = ["pointer", "caret", "restored"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IConfigService _config = config ?? throw new ArgumentNullException(nameof(config));

    public async Task<ClipboardPresentationPreferences> GetPreferencesAsync(CancellationToken cancellationToken = default)
    {
        await _config.InitializeAsync(cancellationToken);
        var configuredPositionMode = await _config.GetAsync(ConfigKeys.ClipboardPresentationPositionMode, cancellationToken);
        var positionMode = configuredPositionMode is not null && SupportedPositionModes.Contains(configuredPositionMode, StringComparer.Ordinal)
            ? configuredPositionMode
            : DefaultPositionMode;
        var lastClosedRaw = await _config.GetAsync(ConfigKeys.ClipboardPresentationLastClosedPlacement, cancellationToken);
        return new ClipboardPresentationPreferences(positionMode, TryDeserializePlacement(lastClosedRaw));
    }

    public async Task<ClipboardPresentationPreferences> SetPositionModeAsync(string positionMode, CancellationToken cancellationToken = default)
    {
        var normalized = positionMode?.Trim() ?? string.Empty;
        if (!SupportedPositionModes.Contains(normalized, StringComparer.Ordinal))
        {
            throw new PresentationConfigurationException($"Position mode '{positionMode}' is not supported; expected pointer, caret or restored.");
        }

        await _config.InitializeAsync(cancellationToken);
        await _config.SetAsync(ConfigKeys.ClipboardPresentationPositionMode, normalized, cancellationToken);
        return await GetPreferencesAsync(cancellationToken);
    }

    public async Task SetLastClosedPlacementAsync(ClipboardPlacementDto placement, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizePlacement(placement);
        await _config.InitializeAsync(cancellationToken);
        await _config.SetAsync(ConfigKeys.ClipboardPresentationLastClosedPlacement, JsonSerializer.Serialize(normalized, Json), cancellationToken);
    }

    private static ClipboardPlacementDto NormalizePlacement(ClipboardPlacementDto? placement)
    {
        if (placement is null
            || string.IsNullOrWhiteSpace(placement.MonitorId)
            || placement.MonitorId.Length > 256
            || placement.X is < -100_000 or > 100_000
            || placement.Y is < -100_000 or > 100_000
            || placement.Width is < 1 or > 10_000
            || placement.Height is < 1 or > 10_000
            || placement.Dpi is < 96 or > 768)
        {
            throw new PresentationConfigurationException("The last closed placement is outside the supported numeric bounds.");
        }

        return placement;
    }

    private static ClipboardPlacementDto? TryDeserializePlacement(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            return NormalizePlacement(JsonSerializer.Deserialize<ClipboardPlacementDto>(raw, Json));
        }
        catch (JsonException)
        {
            return null;
        }
        catch (PresentationConfigurationException)
        {
            return null;
        }
    }
}

public sealed class PresentationConfigurationException(string message) : Exception(message);
