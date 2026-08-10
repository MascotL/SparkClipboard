namespace SparkClipboard.Background.Config;

/// <summary>
/// Converts the independently persisted navigation settings into the stable
/// communication DTO consumed by the native input adapter.
/// </summary>
public interface IClipboardNavigationConfigurationService
{
    Task<ClipboardNavigationBindings> GetBindingsAsync(CancellationToken cancellationToken = default);
}

public sealed record ClipboardNavigationBindings(
    IReadOnlyList<ClipboardNavigationKeyBinding> MovePrevious,
    IReadOnlyList<ClipboardNavigationKeyBinding> MoveNext,
    IReadOnlyList<ClipboardNavigationKeyBinding> MoveLeft,
    IReadOnlyList<ClipboardNavigationKeyBinding> MoveRight,
    IReadOnlyList<ClipboardNavigationKeyBinding> FocusNext,
    IReadOnlyList<ClipboardNavigationKeyBinding> FocusPrevious,
    IReadOnlyList<ClipboardNavigationKeyBinding> Confirm,
    IReadOnlyList<ClipboardNavigationKeyBinding> Dismiss,
    IReadOnlyList<ClipboardNavigationKeyBinding> PreviewStart);

public sealed record ClipboardNavigationKeyBinding(string Key, bool Ctrl, bool Alt, bool Shift);

public sealed class ClipboardNavigationConfigurationService(IConfigService config) : IClipboardNavigationConfigurationService
{
    private readonly IConfigService _config = config ?? throw new ArgumentNullException(nameof(config));

    public async Task<ClipboardNavigationBindings> GetBindingsAsync(CancellationToken cancellationToken = default)
    {
        await _config.InitializeAsync(cancellationToken);
        return new ClipboardNavigationBindings(
            await ReadAsync(ConfigKeys.ClipboardNavigationMovePrevious, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationMoveNext, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationMoveLeft, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationMoveRight, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationFocusNext, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationFocusPrevious, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationActivate, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationDismiss, cancellationToken),
            await ReadAsync(ConfigKeys.ClipboardNavigationPreviewStart, cancellationToken));
    }

    private async Task<IReadOnlyList<ClipboardNavigationKeyBinding>> ReadAsync(string configKey, CancellationToken cancellationToken)
    {
        var value = await _config.GetAsync(configKey, cancellationToken);
        if (string.Equals(value, "Disabled", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new NavigationConfigurationException($"Navigation setting '{configKey}' has no effective value.");
        }

        return [Parse(configKey, value)];
    }

    private static ClipboardNavigationKeyBinding Parse(string configKey, string value)
    {
        var segments = value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length is < 1 or > 4)
        {
            throw new NavigationConfigurationException($"Navigation setting '{configKey}' is not a valid shortcut.");
        }

        var ctrl = false;
        var alt = false;
        var shift = false;
        string? mainKey = null;
        foreach (var segment in segments)
        {
            if (segment.Equals("Ctrl", StringComparison.OrdinalIgnoreCase))
            {
                if (ctrl) throw DuplicateModifier(configKey, segment);
                ctrl = true;
                continue;
            }
            if (segment.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                if (alt) throw DuplicateModifier(configKey, segment);
                alt = true;
                continue;
            }
            if (segment.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                if (shift) throw DuplicateModifier(configKey, segment);
                shift = true;
                continue;
            }
            if (mainKey is not null)
            {
                throw new NavigationConfigurationException($"Navigation setting '{configKey}' contains more than one main key.");
            }
            mainKey = NormalizeSupportedKey(segment);
        }

        if (mainKey is null)
        {
            throw new NavigationConfigurationException($"Navigation setting '{configKey}' must include a main key.");
        }

        return new ClipboardNavigationKeyBinding(mainKey, ctrl, alt, shift);
    }

    private static NavigationConfigurationException DuplicateModifier(string configKey, string modifier)
        => new($"Navigation setting '{configKey}' repeats modifier '{modifier}'.");

    private static string NormalizeSupportedKey(string value) => value.ToUpperInvariant() switch
    {
        "ARROWUP" => "ArrowUp",
        "ARROWDOWN" => "ArrowDown",
        "ARROWLEFT" => "ArrowLeft",
        "ARROWRIGHT" => "ArrowRight",
        "TAB" => "Tab",
        "ENTER" => "Enter",
        "ESCAPE" => "Escape",
        "SPACE" => "Space",
        _ => throw new NavigationConfigurationException($"Navigation key '{value}' is not supported by the current Windows input adapter.")
    };
}

public sealed class NavigationConfigurationException(string message) : Exception(message);
