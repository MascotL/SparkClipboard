namespace SparkClipboard.Core.Ports;

public interface IPasteExecutor
{
    Task PasteAsync(CancellationToken cancellationToken = default);
}
