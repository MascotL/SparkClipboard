using SparkClipboard.Core.Clipboard;

namespace SparkClipboard.Core.History;

/// <summary>Chooses one coherent, user-facing representation from a multi-format clipboard snapshot.</summary>
public interface IClipboardPresentationPolicy
{
    event EventHandler? Changed;

    ClipboardPresentation Select(IReadOnlyList<ClipboardFormatPayload> formats);
}

public sealed record ClipboardPresentation(ClipboardContentKind Category, ClipboardFormatPayload PrimaryFormat);

/// <summary>
/// Default presentation order. This affects cards only: all original formats remain persisted for full paste.
/// </summary>
public sealed class OrderedClipboardPresentationPolicy : IClipboardPresentationPolicy
{
    public static readonly IReadOnlyList<string> DefaultFormatOrder =
    [
        ClipboardFormatNames.DropFiles,
        ClipboardFormatNames.SparkClipboardFileData,
        ClipboardFormatNames.Png,
        ClipboardFormatNames.Dib,
        ClipboardFormatNames.Html,
        ClipboardFormatNames.RichText,
        ClipboardFormatNames.UnicodeText,
        ClipboardFormatNames.Text
    ];

    private string[] _formatOrder;

    public OrderedClipboardPresentationPolicy(IEnumerable<string>? formatOrder = null)
    {
        _formatOrder = Normalize(formatOrder) ?? DefaultFormatOrder.ToArray();
    }

    public event EventHandler? Changed;

    public ClipboardPresentation Select(IReadOnlyList<ClipboardFormatPayload> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        if (formats.Count == 0) throw new ArgumentException("At least one clipboard format is required.", nameof(formats));
        var order = Volatile.Read(ref _formatOrder);
        var primary = order.Select(name => formats.FirstOrDefault(format => string.Equals(format.FormatName, name, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(format => format is not null)
            ?? formats[0];
        return new ClipboardPresentation(CategoryOf(primary.FormatName), primary);
    }

    public void SetFormatOrder(IEnumerable<string>? formatOrder)
    {
        var normalized = Normalize(formatOrder) ?? DefaultFormatOrder.ToArray();
        if (Volatile.Read(ref _formatOrder).SequenceEqual(normalized, StringComparer.OrdinalIgnoreCase)) return;
        Volatile.Write(ref _formatOrder, normalized);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string[]? Normalize(IEnumerable<string>? values)
    {
        if (values is null) return null;
        var normalized = values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return normalized.Length == 0 ? null : normalized;
    }

    private static ClipboardContentKind CategoryOf(string formatName)
        => formatName switch
        {
            var name when string.Equals(name, ClipboardFormatNames.DropFiles, StringComparison.OrdinalIgnoreCase) || string.Equals(name, ClipboardFormatNames.SparkClipboardFileData, StringComparison.OrdinalIgnoreCase) => ClipboardContentKind.File,
            var name when string.Equals(name, ClipboardFormatNames.Png, StringComparison.OrdinalIgnoreCase) || string.Equals(name, ClipboardFormatNames.Dib, StringComparison.OrdinalIgnoreCase) => ClipboardContentKind.Image,
            _ => ClipboardContentKind.Text
        };
}
