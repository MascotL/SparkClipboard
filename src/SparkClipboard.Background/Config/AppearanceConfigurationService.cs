namespace SparkClipboard.Background.Config;

/// <summary>Owns the small, presentation-safe subset of persisted appearance configuration.</summary>
public interface IAppearanceConfigurationService
{
    Task<string> GetTextFontAsync(CancellationToken cancellationToken = default);
    Task<string> SetTextFontAsync(string fontFamily, CancellationToken cancellationToken = default);
    Task<string> ResetTextFontAsync(CancellationToken cancellationToken = default);
}

public sealed class AppearanceConfigurationService(IConfigService config) : IAppearanceConfigurationService
{
    public const string DefaultTextFontFamily = "Microsoft YaHei UI";
    private const int MaximumFontFamilyLength = 128;
    private readonly IConfigService _config = config ?? throw new ArgumentNullException(nameof(config));

    public async Task<string> GetTextFontAsync(CancellationToken cancellationToken = default)
    {
        await _config.InitializeAsync(cancellationToken);
        var configured = await _config.GetAsync(ConfigKeys.AppearanceTextFontFamily, cancellationToken);
        return TryNormalize(configured, out var normalized) ? normalized : DefaultTextFontFamily;
    }

    public async Task<string> SetTextFontAsync(string fontFamily, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeRequired(fontFamily);
        await _config.InitializeAsync(cancellationToken);
        await _config.SetAsync(ConfigKeys.AppearanceTextFontFamily, normalized, cancellationToken);
        return normalized;
    }

    public async Task<string> ResetTextFontAsync(CancellationToken cancellationToken = default)
    {
        await _config.InitializeAsync(cancellationToken);
        await _config.ResetAsync(ConfigKeys.AppearanceTextFontFamily, cancellationToken);
        return await GetTextFontAsync(cancellationToken);
    }

    private static string NormalizeRequired(string? value)
        => TryNormalize(value, out var normalized)
            ? normalized
            : throw new ArgumentException("fontFamily must be a non-empty font family name of at most 128 characters without control characters.", nameof(value));

    private static bool TryNormalize(string? value, out string normalized)
    {
        normalized = value?.Trim() ?? string.Empty;
        return normalized.Length is > 0 and <= MaximumFontFamilyLength && normalized.All(character => !char.IsControl(character));
    }
}
