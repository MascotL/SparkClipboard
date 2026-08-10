namespace SparkClipboard.Worker.Ipc;

internal sealed record WorkerIpcOptions(string PipeName, int? ParentProcessId)
{
    public const string DefaultPipeName = "SparkClipboard.Worker.v1";

    public static WorkerIpcOptions Parse(string[] args)
    {
        string? pipeName = null;
        int? parentProcessId = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (string.Equals(args[index], "--pipe-name", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                pipeName = args[++index];
            }
            else if (string.Equals(args[index], "--parent-pid", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                if (!int.TryParse(args[++index], out var parsed) || parsed < 1) throw new ArgumentException("--parent-pid must be a positive integer.");
                parentProcessId = parsed;
            }
        }

        var normalized = (pipeName ?? DefaultPipeName).Trim();
        if (normalized.StartsWith("\\\\.\\pipe\\", StringComparison.OrdinalIgnoreCase)) normalized = normalized[9..];
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Contains('\\') || normalized.Contains('/')) throw new ArgumentException("--pipe-name must be a pipe leaf name.");
        return new WorkerIpcOptions(normalized, parentProcessId);
    }
}
