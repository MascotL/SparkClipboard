using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using SparkClipboard.Core.Clipboard;
using SparkClipboard.Core.Files;
using SparkClipboard.Core.Ports;
using SparkClipboard.Core.Services;

namespace SparkClipboard.Worker.Ipc;

internal sealed partial class WorkerClipActionService(
    IClipboardClipStore store,
    ClipboardClipService clips,
    IClipboardSnapshotGateway clipboard,
    string recoveryDirectory,
    ILogger<WorkerClipActionService> logger) : IWorkerClipActionService
{
    private readonly IClipboardClipStore _store = store;
    private readonly ClipboardClipService _clips = clips;
    private readonly IClipboardSnapshotGateway _clipboard = clipboard;
    private readonly string _recoveryDirectory = recoveryDirectory;
    private readonly ILogger<WorkerClipActionService> _logger = logger;

    public Task PasteAsync(string id, CancellationToken cancellationToken)
        => new ClipboardSnapshotRestoreService(_clipboard, new ImportedFileContentService(_clips)).RestoreAsync(ParseId(id), _recoveryDirectory, cancellationToken: cancellationToken);

    public async Task CopyAsPlainTextAsync(string id, CancellationToken cancellationToken)
    {
        var snapshot = await LoadAsync(id, cancellationToken);
        if (string.IsNullOrWhiteSpace(snapshot.SearchText)) throw new WorkerCapabilityException();
        var plainText = new ClipboardSnapshot(
            [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes(snapshot.SearchText + '\0'))],
            DateTimeOffset.UtcNow);
        await _clipboard.RestoreSnapshotAsync(plainText, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Writes an arbitrary short string (e.g. an emoji) to the system clipboard
    /// as CF_UNICODETEXT. It never injects keystrokes; the host performs the
    /// final Ctrl+V after validating the live foreground target.
    /// </summary>
    public async Task WritePlainTextAsync(string text, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 64)
        {
            throw new ArgumentException("params.text must be a non-empty string of at most 64 characters.");
        }

        var plainText = new ClipboardSnapshot(
            [new ClipboardFormatPayload(0, ClipboardFormatNames.UnicodeText, Encoding.Unicode.GetBytes(text + '\0'))],
            DateTimeOffset.UtcNow);
        await _clipboard.RestoreSnapshotAsync(plainText, cancellationToken: cancellationToken);
    }

    public async Task OpenLinkAsync(string id, CancellationToken cancellationToken)
    {
        var text = (await LoadAsync(id, cancellationToken)).SearchText?.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) throw new WorkerCapabilityException();
        OpenShell(uri.AbsoluteUri);
    }

    public async Task SearchWebAsync(string id, CancellationToken cancellationToken)
    {
        var text = (await LoadAsync(id, cancellationToken)).SearchText;
        if (string.IsNullOrWhiteSpace(text)) throw new WorkerCapabilityException();
        OpenShell("https://www.bing.com/search?q=" + Uri.EscapeDataString(text));
    }

    public async Task RevealOriginalAsync(string id, CancellationToken cancellationToken)
    {
        var snapshot = await LoadAsync(id, cancellationToken);
        var drop = snapshot.Formats.FirstOrDefault(format => string.Equals(format.FormatName, ClipboardFormatNames.DropFiles, StringComparison.OrdinalIgnoreCase));
        var path = drop is null ? null : ClipDescriptionBuilder.ReadDropFiles(drop.Data.Span).FirstOrDefault(candidate => File.Exists(candidate) || Directory.Exists(candidate));
        if (path is null) throw new WorkerFileMissingException();
        if (Directory.Exists(path)) OpenShell(path);
        else Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    private async Task<ClipboardSnapshot> LoadAsync(string id, CancellationToken cancellationToken)
        => await _store.LoadSnapshotAsync(ParseId(id), cancellationToken) ?? throw new KeyNotFoundException();

    private static long ParseId(string id)
        => long.TryParse(id, out var value) && value > 0 ? value : throw new ArgumentException("params.id is invalid.");

    private static void OpenShell(string target)
        => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
}

internal interface IWorkerClipActionService
{
    Task PasteAsync(string id, CancellationToken cancellationToken);
    Task CopyAsPlainTextAsync(string id, CancellationToken cancellationToken);
    Task WritePlainTextAsync(string text, CancellationToken cancellationToken);
    Task OpenLinkAsync(string id, CancellationToken cancellationToken);
    Task SearchWebAsync(string id, CancellationToken cancellationToken);
    Task RevealOriginalAsync(string id, CancellationToken cancellationToken);
}

internal sealed class WorkerCapabilityException : Exception;
internal sealed class WorkerFileMissingException : Exception;
