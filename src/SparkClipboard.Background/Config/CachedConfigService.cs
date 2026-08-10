using SparkClipboard.Core.Caching;

namespace SparkClipboard.Background.Config;

/// <summary>
/// Cache-aside decorator over <see cref="IConfigService"/>. Reads go through the cache first and
/// fall back to the underlying service when missing (then backfill the cache); writes hit the
/// database first and invalidate the cache entry afterwards so the next read observes the new value.
/// </summary>
public sealed class CachedConfigService : IConfigService
{
    private readonly IConfigService _inner;
    private readonly ICacheStore<ConfigEntry> _cache;

    public CachedConfigService(IConfigService inner, ICacheStore<ConfigEntry> cache)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
    }

    public event EventHandler<ConfigEntry>? Changed
    {
        add => _inner.Changed += value;
        remove => _inner.Changed -= value;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => _inner.InitializeAsync(cancellationToken);

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
        => (await GetEntryAsync(key, cancellationToken).ConfigureAwait(false))?.EffectiveValue;

    public Task<ConfigEntry?> GetEntryAsync(string key, CancellationToken cancellationToken = default)
        => _cache.GetAsync(key, ct => _inner.GetEntryAsync(key, ct), cancellationToken);

    public Task<IReadOnlyList<ConfigEntry>> GetGroupAsync(string group, CancellationToken cancellationToken = default)
        => _inner.GetGroupAsync(group, cancellationToken);

    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        await _inner.SetAsync(key, value, cancellationToken).ConfigureAwait(false);
        _cache.Invalidate(key);
    }

    public async Task ResetAsync(string key, CancellationToken cancellationToken = default)
    {
        await _inner.ResetAsync(key, cancellationToken).ConfigureAwait(false);
        _cache.Invalidate(key);
    }

    public async Task ResetGroupAsync(string group, CancellationToken cancellationToken = default)
    {
        await _inner.ResetGroupAsync(group, cancellationToken).ConfigureAwait(false);
        _cache.InvalidatePrefix(group + ".");
    }

    public async Task ResetAllAsync(CancellationToken cancellationToken = default)
    {
        await _inner.ResetAllAsync(cancellationToken).ConfigureAwait(false);
        _cache.Clear();
    }

    /// <summary>Warms the cache once at startup from the known configuration catalog.</summary>
    public async Task PrewarmAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ConfigCatalog.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var loaded = await _inner.GetEntryAsync(entry.Key, cancellationToken).ConfigureAwait(false);
            if (loaded is not null) _cache.Set(entry.Key, loaded);
        }
    }
}
