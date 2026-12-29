using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace InteractionIntel.Api.Services.Security;

/// <summary>
/// Short-lived, single-use opaque codes held in memory: SSE stream tickets
/// (so EventSource never carries a JWT in its URL) and OAuth hand-off codes
/// (so the redirect back to the SPA never carries a JWT either).
///
/// Redemption is an atomic remove, so a code can be used exactly once even
/// under concurrent requests. Codes are scoped by purpose: a stream ticket
/// cannot be exchanged for a login and vice versa. In-memory by design — a
/// restart simply invalidates outstanding codes, which live 60 seconds anyway.
/// (Multi-instance deployments need sticky sessions for these two hand-offs.)
/// </summary>
public sealed class OneTimeCodeStore
{
    public const string StreamTicket = "stream";
    public const string OAuthExchange = "oauth";
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Func<DateTimeOffset> _clock;
    private long _issued;

    private sealed record Entry(string Purpose, string Payload, DateTimeOffset ExpiresAt);

    public OneTimeCodeStore() : this(() => DateTimeOffset.UtcNow) { }

    /// <summary>For tests: inject a clock.</summary>
    public OneTimeCodeStore(Func<DateTimeOffset> clock) => _clock = clock;

    public string Issue(string purpose, string payload, TimeSpan? lifetime = null)
    {
        if (Interlocked.Increment(ref _issued) % 64 == 0) Purge();
        var code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _entries[code] = new Entry(purpose, payload, _clock() + (lifetime ?? DefaultLifetime));
        return code;
    }

    /// <summary>Consumes the code. Returns false if unknown, expired, already used or issued for another purpose.</summary>
    public bool TryRedeem(string purpose, string? code, out string payload)
    {
        payload = string.Empty;
        if (string.IsNullOrWhiteSpace(code) || code.Length > 128) return false;
        if (!_entries.TryRemove(code, out var entry)) return false;
        if (entry.ExpiresAt < _clock()) return false;
        if (!string.Equals(entry.Purpose, purpose, StringComparison.Ordinal)) return false;
        payload = entry.Payload;
        return true;
    }

    private void Purge()
    {
        var now = _clock();
        foreach (var (key, entry) in _entries)
            if (entry.ExpiresAt < now) _entries.TryRemove(key, out _);
    }
}
