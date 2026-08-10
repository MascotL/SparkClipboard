using System.Text.Json;
using SparkClipboard.Background.Config;
using SparkClipboard.Core.History;
using SparkClipboard.Core.Ports;

namespace SparkClipboard.Background.SourceApplications;

/// <summary>
/// Public-ready source-application operations. Callers use only <see cref="SourceApplicationListItem.PublicId"/>;
/// the executable path is resolved and retained inside the backend.
/// </summary>
public sealed class SourceApplicationService
{
    private readonly IClipboardClipStore _store;
    private readonly IConfigService _config;

    public SourceApplicationService(IClipboardClipStore store, IConfigService config)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public Task<IReadOnlyList<SourceApplicationListItem>> ListAsync(CancellationToken cancellationToken = default)
        => _store.ListSourceApplicationsAsync(cancellationToken);

    public async Task SetExcludedSourceApplicationsAsync(
        IEnumerable<string> publicIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(publicIds);
        await _config.InitializeAsync(cancellationToken);
        var sourceIds = new List<string>();
        foreach (var publicId in publicIds.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal))
        {
            var sourceId = await _store.ResolveSourceApplicationIdAsync(publicId, cancellationToken);
            if (sourceId is null)
            {
                throw new KeyNotFoundException($"Source application '{publicId}' was not found.");
            }

            sourceIds.Add(sourceId);
        }

        await _config.SetAsync(
            ConfigKeys.CaptureExcludedSourceAppIds,
            JsonSerializer.Serialize(sourceIds),
            cancellationToken);
    }

    public async Task ResetExcludedSourceApplicationsAsync(CancellationToken cancellationToken = default)
    {
        await _config.InitializeAsync(cancellationToken);
        await _config.ResetAsync(ConfigKeys.CaptureExcludedSourceAppIds, cancellationToken);
    }
}
