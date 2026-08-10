using System.Text;
using SparkClipboard.Core.Clipboard;

namespace SparkClipboard.Background.Clipboard;

/// <summary>
/// Short-lived protection against clipboard synchronizers repeatedly rewriting the same text
/// with inserted or expanded blank lines. It stores hashes only and never changes a captured snapshot.
/// </summary>
public sealed class TextSyncLoopProtection
{
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(10);
    private const int DefaultCapacity = 256;
    private readonly object _gate = new();
    private readonly Dictionary<uint, Observation> _observations = [];
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _lifetime;
    private readonly int _capacity;

    public TextSyncLoopProtection(TimeProvider? timeProvider = null, TimeSpan? lifetime = null, int capacity = DefaultCapacity)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _lifetime = lifetime ?? DefaultLifetime;
        _capacity = capacity;
        if (_lifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(lifetime));
        if (_capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
    }

    /// <summary>Returns an observation decision. A raw-CRC match is deliberately not suppressed: normal storage deduplication owns it.</summary>
    public TextSyncLoopProtectionResult Observe(ClipboardSnapshot snapshot, uint rawCrc)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var text = ExtractText(snapshot.Formats);
        if (string.IsNullOrEmpty(text)) return TextSyncLoopProtectionResult.NotApplicable;

        var fingerprint = ComputeFingerprint(Normalize(text));
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            RemoveExpired(now);
            var suppressed = _observations.TryGetValue(fingerprint, out var existing) && existing.LastRawCrc != rawCrc;
            var count = suppressed ? existing!.SuppressedCount + 1 : 0;
            _observations[fingerprint] = new Observation(rawCrc, now, now + _lifetime, count);
            TrimToCapacity();
            return new TextSyncLoopProtectionResult(suppressed, fingerprint.ToString("X8"), count);
        }
    }

    public void Clear()
    {
        lock (_gate) _observations.Clear();
    }

    private static string? ExtractText(IReadOnlyList<ClipboardFormatPayload> formats)
    {
        var supportsText = formats.Any(format =>
            string.Equals(format.FormatName, ClipboardFormatNames.UnicodeText, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(format.FormatName, ClipboardFormatNames.Text, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(format.FormatName, ClipboardFormatNames.Html, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(format.FormatName, ClipboardFormatNames.RichText, StringComparison.OrdinalIgnoreCase));
        return supportsText ? ClipSearchTextBuilder.Build(formats) : null;
    }

    private static string Normalize(string text)
    {
        // 统一所有换行符为单个 LF，再把连续换行折叠为一个 CRLF：
        // "A\r\n\r\nB" -> "A\r\nB", "A\n\n\n\nB" -> "A\r\nB", "A\rB" -> "A\r\nB"。
        // 原始快照与存储字节保持原样，这里只用于短时保护指纹。
        var unified = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var normalized = new StringBuilder(unified.Length);
        var lastWasNewline = false;
        foreach (var ch in unified)
        {
            if (ch == '\n')
            {
                if (lastWasNewline) continue;
                lastWasNewline = true;
                normalized.Append('\n');
            }
            else
            {
                lastWasNewline = false;
                normalized.Append(ch);
            }
        }

        return normalized.ToString().Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    private static uint ComputeFingerprint(string text)
        => Crc32ClipFingerprint.Compute(Encoding.UTF8.GetBytes(text));

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var key in _observations.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToArray())
        {
            _observations.Remove(key);
        }
    }

    private void TrimToCapacity()
    {
        while (_observations.Count > _capacity)
        {
            var oldest = _observations.MinBy(pair => pair.Value.LastObservedAt).Key;
            _observations.Remove(oldest);
        }
    }

    private sealed record Observation(uint LastRawCrc, DateTimeOffset LastObservedAt, DateTimeOffset ExpiresAt, int SuppressedCount);
}

public sealed record TextSyncLoopProtectionResult(bool IsSuppressed, string? FingerprintPrefix, int SuppressedCount)
{
    public static readonly TextSyncLoopProtectionResult NotApplicable = new(false, null, 0);
}
