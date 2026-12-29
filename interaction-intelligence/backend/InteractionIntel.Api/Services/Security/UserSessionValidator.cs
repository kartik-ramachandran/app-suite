using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using InteractionIntel.Api.Data;

namespace InteractionIntel.Api.Services.Security;

/// <summary>
/// Decides whether a signed JWT still represents a live session: the user must
/// exist, be active, and the token's "tv" claim must equal the user's current
/// TokenVersion. State is cached per user for a few seconds so this is not a
/// database round-trip on every request; anything that changes it
/// (<see cref="Invalidate"/>) evicts the cache entry immediately.
/// </summary>
public sealed class UserSessionValidator
{
    public const string TokenVersionClaim = "tv";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    private readonly IMemoryCache _cache;
    private readonly IServiceScopeFactory _scopes;

    public UserSessionValidator(IMemoryCache cache, IServiceScopeFactory scopes)
    {
        _cache = cache;
        _scopes = scopes;
    }

    private sealed record UserState(bool IsActive, int TokenVersion, bool IsAdmin);

    private static string Key(string userId) => "session-state:" + userId;

    public Task<bool> IsValidAsync(string? userId, int tokenVersion, CancellationToken ct = default) =>
        IsValidAsync(userId, tokenVersion, claimsAdmin: false, ct);

    /// <param name="claimsAdmin">The token carries the Admin role: also require the user to still be an
    /// administrator, so demoting someone ends their admin access without waiting for the token to expire.</param>
    public async Task<bool> IsValidAsync(string? userId, int tokenVersion, bool claimsAdmin, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return false;

        var state = await _cache.GetOrCreateAsync(Key(userId), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheFor;
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
            return await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new UserState(u.IsActive, u.TokenVersion, u.IsAdmin))
                .FirstOrDefaultAsync(ct);
        });

        return state is { IsActive: true } && state.TokenVersion == tokenVersion && (!claimsAdmin || state.IsAdmin);
    }

    /// <summary>Reads the "tv" claim; tokens minted before versioning carry none and count as version 0.</summary>
    public static int ReadTokenVersion(System.Security.Claims.ClaimsPrincipal principal)
        => int.TryParse(principal.FindFirst(TokenVersionClaim)?.Value, out var v) ? v : 0;

    public void Invalidate(string userId) => _cache.Remove(Key(userId));
}
