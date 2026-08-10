using Microsoft.Extensions.Logging;

namespace SparkClipboard.Worker;

public sealed record WorkerLoggingOptions(bool ConsoleEnabled, LogLevel MinimumLevel, string[] WorkerArguments)
{
    public static WorkerLoggingOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var remaining = new List<string>();
        var console = false;
        var minimum = LogLevel.Information;

        for (var index = 0; index < args.Length; index++)
        {
            if (string.Equals(args[index], "--console", StringComparison.OrdinalIgnoreCase))
            {
                console = true;
                continue;
            }

            if (string.Equals(args[index], "--log-level", StringComparison.OrdinalIgnoreCase))
            {
                if (++index >= args.Length
                    || !Enum.TryParse<LogLevel>(args[index], ignoreCase: true, out minimum))
                {
                    throw new ArgumentException("--log-level must be followed by a valid log level.", nameof(args));
                }

                continue;
            }

            remaining.Add(args[index]);
        }

        return new WorkerLoggingOptions(console, minimum, remaining.ToArray());
    }
}
