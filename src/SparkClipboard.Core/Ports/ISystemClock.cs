namespace SparkClipboard.Core.Ports;

public interface ISystemClock
{
    DateTimeOffset UtcNow { get; }
}
