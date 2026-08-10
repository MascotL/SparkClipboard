namespace SparkClipboard.Background.Config;

/// <summary>
/// Aggregates every persisted keyboard binding consumed by the native input
/// adapter: global host actions and in-panel navigation actions. Physical keys
/// remain configuration facts owned by the Worker; Rust only receives the DTO.
/// </summary>
public interface IInputConfigurationService
{
    Task<InputBindingsDto> GetBindingsAsync(CancellationToken cancellationToken = default);
}

public sealed record InputBindingsDto(GlobalInputBindings Global, ClipboardNavigationBindings PanelNavigation);

public sealed record GlobalInputBindings(IReadOnlyList<InputKeyBinding> ToggleClipboardPanel);

public sealed record InputKeyBinding(string Key, bool Ctrl, bool Alt, bool Shift, bool Meta);

public sealed class InputConfigurationService(IConfigService config, IClipboardNavigationConfigurationService navigation) : IInputConfigurationService
{
    private readonly IConfigService _config = config ?? throw new ArgumentNullException(nameof(config));
    private readonly IClipboardNavigationConfigurationService _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

    public async Task<InputBindingsDto> GetBindingsAsync(CancellationToken cancellationToken = default)
    {
        await _config.InitializeAsync(cancellationToken);
        var toggle = await ReadGlobalAsync(ConfigKeys.ClipboardActivationToggleHotkey, cancellationToken);
        var panelNavigation = await _navigation.GetBindingsAsync(cancellationToken);
        return new InputBindingsDto(new GlobalInputBindings(toggle), panelNavigation);
    }

    private async Task<IReadOnlyList<InputKeyBinding>> ReadGlobalAsync(string configKey, CancellationToken cancellationToken)
    {
        var value = await _config.GetAsync(configKey, cancellationToken);
        if (string.Equals(value, "Disabled", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InputConfigurationException($"Input setting '{configKey}' has no effective value.");
        }

        return [ShortcutParser.Parse(configKey, value)];
    }
}

/// <summary>Parses persisted shortcut text into the stable communication DTO.</summary>
public static class ShortcutParser
{
    public static InputKeyBinding Parse(string configKey, string value)
    {
        var segments = value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length is < 1 or > 5)
        {
            throw new InputConfigurationException($"Input setting '{configKey}' is not a valid shortcut.");
        }

        var ctrl = false;
        var alt = false;
        var shift = false;
        var meta = false;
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
            if (segment.Equals("Win", StringComparison.OrdinalIgnoreCase) || segment.Equals("Meta", StringComparison.OrdinalIgnoreCase))
            {
                if (meta) throw DuplicateModifier(configKey, segment);
                meta = true;
                continue;
            }
            if (mainKey is not null)
            {
                throw new InputConfigurationException($"Input setting '{configKey}' contains more than one main key.");
            }
            mainKey = NormalizeKey(segment);
        }

        if (mainKey is null)
        {
            throw new InputConfigurationException($"Input setting '{configKey}' must include a main key.");
        }

        return new InputKeyBinding(mainKey, ctrl, alt, shift, meta);
    }

    private static InputConfigurationException DuplicateModifier(string configKey, string modifier)
        => new($"Input setting '{configKey}' repeats modifier '{modifier}'.");

    private static string NormalizeKey(string value) => value.ToUpperInvariant() switch
    {
        "ARROWUP" => "ArrowUp",
        "ARROWDOWN" => "ArrowDown",
        "ARROWLEFT" => "ArrowLeft",
        "ARROWRIGHT" => "ArrowRight",
        "TAB" => "Tab",
        "ENTER" => "Enter",
        "ESCAPE" => "Escape",
        "SPACE" => "Space",
        "BACKSPACE" => "Backspace",
        "DELETE" => "Delete",
        "HOME" => "Home",
        "END" => "End",
        "PAGEUP" => "PageUp",
        "PAGEDOWN" => "PageDown",
        "INSERT" => "Insert",
        _ when value.Length == 1 && value[0] is >= 'A' and <= 'Z' => value,
        _ when value.Length == 1 && value[0] is >= '0' and <= '9' => value,
        _ when value.Length > 1 && value[0] == 'F' && int.TryParse(value.AsSpan(1), out var functionKey) && functionKey is >= 1 and <= 24 => value,
        _ => throw new InputConfigurationException($"Input key '{value}' is not supported.")
    };
}

public sealed class InputConfigurationException(string message) : Exception(message);
