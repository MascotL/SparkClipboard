namespace SparkClipboard.Background.Config;

public interface IConfigService
{
    event EventHandler<ConfigEntry>? Changed;
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);
    Task<ConfigEntry?> GetEntryAsync(string key, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConfigEntry>> GetGroupAsync(string group, CancellationToken cancellationToken = default);
    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);
    Task ResetAsync(string key, CancellationToken cancellationToken = default);
    Task ResetGroupAsync(string group, CancellationToken cancellationToken = default);
    Task ResetAllAsync(CancellationToken cancellationToken = default);
}
