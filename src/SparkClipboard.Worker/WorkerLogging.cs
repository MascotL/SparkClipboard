using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SparkClipboard.Core.Logging;

namespace SparkClipboard.Worker;

public static class WorkerLogging
{
    public static ILoggerFactory CreateFactory(LoggingOptions options)
    {
        if (!options.ConsoleEnabled)
        {
            return NullLoggerFactory.Instance;
        }

        WorkerConsole.EnsureAttached();
        return LoggerFactory.Create(builder => builder
            .SetMinimumLevel(options.MinimumLevel)
            .AddSimpleConsole(console =>
            {
                console.SingleLine = true;
                console.TimestampFormat = "HH:mm:ss ";
            }));
    }
}
