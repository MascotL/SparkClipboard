using System.IO;

namespace SparkClipboard.Worker;

internal sealed record WorkerPaths(
    string RootDirectory,
    string DatabasePath,
    string DragFilesDirectory,
    string ConfigDatabasePath)
{
    public static WorkerPaths Create(string[] args)
    {
        var root = ReadDataDirectory(args)
            ?? Path.Combine(Directory.GetCurrentDirectory(), ".local-data", "SparkClipboard");

        root = Path.GetFullPath(root);
        Directory.CreateDirectory(root);

        return new WorkerPaths(
            root,
            Path.Combine(root, "data.db"),
            Path.Combine(root, "drag-files"),
            Path.Combine(root, "config.db"));
    }

    private static string? ReadDataDirectory(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < args.Length)
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
