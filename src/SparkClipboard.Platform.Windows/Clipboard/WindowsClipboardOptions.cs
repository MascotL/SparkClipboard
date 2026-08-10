namespace SparkClipboard.Platform.Windows.Clipboard;

public sealed record WindowsClipboardOptions
{
    public int RetryCount { get; init; } = 5;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(40);

    public string SelfWriteFormatName { get; init; } = "SparkClipboard.Internal.SelfWriteToken";
}
