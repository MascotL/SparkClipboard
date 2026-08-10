using SparkClipboard.Core.Ports;

namespace SparkClipboard.Core.Services;

public sealed class SystemClock : ISystemClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
