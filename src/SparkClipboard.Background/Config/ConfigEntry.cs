namespace SparkClipboard.Background.Config;

public sealed record ConfigEntry(string Key, string Group, string? Value, string? DefaultValue)
{
    public string? EffectiveValue => Value ?? DefaultValue;
}
