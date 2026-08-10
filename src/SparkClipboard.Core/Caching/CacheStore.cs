using System.Collections.Concurrent;

namespace SparkClipboard.Core.Caching;

/// <summary>How cached data behaves, decided by the data owner at cache creation time.</summary>
public enum CacheDataKind
{
    /// <summary>Content can change: write-through invalidation and TTL are the main safety nets.</summary>
    Mutable,

    /// <summary>Content never changes once stored (e.g. hash-named PNG files): capacity eviction only.</summary>
    Immutable
}

public sealed record CacheOptions
{
    public CacheDataKind Kind { get; init; } = CacheDataKind.Mutable;

    /// <summary>Maximum number of entries before least-recently-used eviction starts.</summary>
    public int Capacity { get; init; } = 256;

    /// <summary>Optional per-entry lifetime. Null means entries live until evicted or invalidated.</summary>
    public TimeSpan? Ttl { get; init; }

    /// <summary>Optional size estimator used to enforce <see cref="MaxTotalBytes"/> for value-heavy caches.</summary>
    public Func<object?, long>? SizeProvider { get; init; }

    /// <summary>Optional total estimated byte budget; 0 disables the byte-based limit.</summary>
    public long MaxTotalBytes { get; init; }
}

/// <summary>
/// Generic process-local cache façade. Loaders are the only integration point: they may read SQLite,
/// read files, or call any other source, and the store handles hit/miss/backfill/eviction.
/// A loader returning null is deliberately not cached so "absent" states never become permanent.
/// </summary>
public interface ICacheStore<TValue>
{
    Task<TValue?> GetAsync(string key, Func<CancellationToken, Task<TValue?>> loader, CancellationToken cancellationToken = default);
    void Set(string key, TValue? value);
    void Invalidate(string key);
    void InvalidatePrefix(string prefix);
    void Clear();
}

/// <summary>In-memory cache with TTL, LRU capacity eviction, an optional byte budget, and per-key coalescing.</summary>
public sealed class MemoryCacheStore<TValue> : ICacheStore<TValue>
{
    private readonly CacheOptions _options;
    private readonly Func<object?, long> _sizeProvider;
    private readonly ConcurrentDictionary<string, Lazy<Task<TValue?>>> _loaders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private long _totalBytes;

    public MemoryCacheStore(CacheOptions? options = null)
    {
        _options = options ?? new CacheOptions();
        _sizeProvider = _options.SizeProvider ?? (_ => 0);
    }

    public async Task<TValue?> GetAsync(string key, Func<CancellationToken, Task<TValue?>> loader, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(loader);
        if (TryRead(key, out var hit)) return hit;

        // Per-key coalescing: concurrent callers share one loader task instead of stampeding the source.
        var lazy = _loaders.GetOrAdd(key, _ => new Lazy<Task<TValue?>>(
            () => LoadAndBackfillAsync(key, loader, cancellationToken), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return await lazy.Value.ConfigureAwait(false);
        }
        finally
        {
            if (lazy.IsValueCreated && lazy.Value.IsCompleted)
            {
                _loaders.TryRemove(key, out _);
            }
        }
    }

    public void Set(string key, TValue? value)
    {
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("Cache key must be non-empty.", nameof(key));
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                _totalBytes -= existing.SizeBytes;
            }

            var entry = new CacheEntry(value, _options.Ttl is null ? null : DateTimeOffset.UtcNow + _options.Ttl.Value, _sizeProvider(value));
            _entries[key] = entry;
            _totalBytes += entry.SizeBytes;
            EvictLocked();
        }
    }

    public void Invalidate(string key)
    {
        lock (_gate)
        {
            RemoveLocked(key);
        }
    }

    public void InvalidatePrefix(string prefix)
    {
        lock (_gate)
        {
            foreach (var key in _entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            {
                RemoveLocked(key);
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _totalBytes = 0;
        }
    }

    private async Task<TValue?> LoadAndBackfillAsync(string key, Func<CancellationToken, Task<TValue?>> loader, CancellationToken cancellationToken)
    {
        var value = await loader(cancellationToken).ConfigureAwait(false);
        if (value is not null)
        {
            Set(key, value);
        }

        return value;
    }

    private bool TryRead(string key, out TValue? value)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry)) { value = default; return false; }
            if (entry.ExpiresAt is { } expiresAt && expiresAt <= DateTimeOffset.UtcNow)
            {
                RemoveLocked(key);
                value = default;
                return false;
            }

            entry.LastAccessTicks = Environment.TickCount64;
            value = entry.Value;
            return true;
        }
    }

    private void RemoveLocked(string key)
    {
        if (_entries.Remove(key, out var entry))
        {
            _totalBytes -= entry.SizeBytes;
        }
    }

    private void EvictLocked()
    {
        while (_entries.Count > Math.Max(1, _options.Capacity)
            || (_options.MaxTotalBytes > 0 && _totalBytes > _options.MaxTotalBytes))
        {
            var oldest = _entries
                .OrderBy(pair => pair.Value.LastAccessTicks)
                .Select(pair => pair.Key)
                .FirstOrDefault();
            if (oldest is null) break;
            RemoveLocked(oldest);
        }
    }

    private sealed record CacheEntry(TValue? Value, DateTimeOffset? ExpiresAt, long SizeBytes)
    {
        public long LastAccessTicks { get; set; } = Environment.TickCount64;
    }
}
