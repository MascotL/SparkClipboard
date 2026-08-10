using Microsoft.Extensions.Logging;

namespace SparkClipboard.Core.Logging;

public sealed record LoggingOptions(bool ConsoleEnabled, LogLevel MinimumLevel);
