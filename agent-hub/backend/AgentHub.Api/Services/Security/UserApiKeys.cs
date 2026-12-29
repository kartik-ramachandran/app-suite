using Microsoft.EntityFrameworkCore;
using AgentHub.Api.Data;
using AgentHub.Api.Models;

namespace AgentHub.Api.Services.Security;

/// <summary>
/// Personal API keys (X-GenPrompt-Header). Looked up by the SHA-256 of the key
/// (indexed KeyHash), the same way org keys are — one indexed query, no matter
/// how many keys exist. Keys are 40 random base64 characters, so an unsalted
/// fast hash is the right tool; BCrypt here only made every request verify
/// every key in the table, which was a CPU denial of service.
///
/// Keys minted before KeyHash existed only have a BCrypt hash. For those, only
/// the rows sharing the key's visible prefix are BCrypt-checked (normally one),
/// and a match is migrated by writing its KeyHash.
/// </summary>
public static class UserApiKeys
{
    public const int PrefixLength = 12;

    public static string Hash(string rawKey) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(rawKey.Trim()))).ToLowerInvariant();

    public static string DisplayPrefix(string rawKey) => rawKey[..Math.Min(PrefixLength, rawKey.Length)] + "...";

    public static async Task<ApiKey?> FindActiveAsync(PromptDbContext db, string? providedKey, bool includeUser = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(providedKey)) return null;
        providedKey = providedKey.Trim();
        if (providedKey.Length < 16 || providedKey.Length > 200) return null;

        var hash = Hash(providedKey);
        IQueryable<ApiKey> keys = db.ApiKeys;
        if (includeUser) keys = keys.Include(k => k.User);

        var match = await keys.FirstOrDefaultAsync(k => k.IsActive && k.Type != "org" && k.KeyHash == hash, ct);
        if (match != null) return match;

        // Legacy BCrypt-only rows: verify just the handful sharing the visible prefix.
        var prefix = DisplayPrefix(providedKey);
        var candidates = await keys
            .Where(k => k.IsActive && k.Type != "org" && k.KeyHash == null && k.KeyPrefix == prefix)
            .Take(5)
            .ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            if (!AuthService.SafeVerify(providedKey, candidate.Key)) continue;
            candidate.KeyHash = hash;
            await db.SaveChangesAsync(ct);
            return candidate;
        }
        return null;
    }
}
