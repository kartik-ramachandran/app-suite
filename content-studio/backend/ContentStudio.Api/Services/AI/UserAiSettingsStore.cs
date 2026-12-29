using Microsoft.EntityFrameworkCore;
using ContentStudio.Api.Data;
using ContentStudio.Api.Models;

namespace ContentStudio.Api.Services;

/// <summary>
/// The only place users' own AI keys are read from or written to the database.
/// They are encrypted at rest (AES-GCM, <see cref="SecretProtector"/>); outside
/// this class a loaded <see cref="UserAiSettings"/> is a detached copy holding
/// usable keys, so it must never be serialized or logged.
///
/// Rows written before encryption hold plaintext: those are used as-is and
/// re-saved encrypted on first read, so the table converges without a migration.
/// </summary>
public sealed class UserAiSettingsStore
{
    private readonly PromptDbContext _db;
    private readonly SecretProtector _secrets;
    private readonly ILogger<UserAiSettingsStore> _logger;

    public UserAiSettingsStore(PromptDbContext db, SecretProtector secrets, ILogger<UserAiSettingsStore> logger)
    {
        _db = db;
        _secrets = secrets;
        _logger = logger;
    }

    /// <summary>
    /// The user's settings with keys decrypted, or null when they have none. A key
    /// that no longer decrypts (master key rotated or lost) comes back null, as if
    /// it had not been saved, so the user is asked for it again.
    /// </summary>
    public async Task<UserAiSettings?> LoadAsync(string? userId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(userId)) return null;
        var s = await _db.UserAiSettings.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (s == null) return null;

        await EncryptLegacyAsync(s, ct);
        s.OpenAiKey = Reveal(s.OpenAiKey, userId);
        s.AzureOpenAiKey = Reveal(s.AzureOpenAiKey, userId);
        s.BedrockAccessKey = Reveal(s.BedrockAccessKey, userId);
        s.BedrockSecretKey = Reveal(s.BedrockSecretKey, userId);
        return s;
    }

    /// <summary>
    /// Create or change the user's settings. <paramref name="change"/> assigns new
    /// keys in plain text and they are encrypted before saving; keys it leaves
    /// alone are still in their stored form, so it must not read them.
    /// </summary>
    public async Task UpdateAsync(string userId, Action<UserAiSettings> change, CancellationToken ct = default)
    {
        var stored = await _db.UserAiSettings.FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (stored == null)
        {
            stored = new UserAiSettings { UserId = userId };
            _db.UserAiSettings.Add(stored);
        }

        var before = Keys(stored);
        change(stored);
        // Only touch what changed or is still plaintext: an unreadable old key
        // must not be encrypted a second time.
        stored.OpenAiKey = Seal(stored.OpenAiKey, before.OpenAi);
        stored.AzureOpenAiKey = Seal(stored.AzureOpenAiKey, before.Azure);
        stored.BedrockAccessKey = Seal(stored.BedrockAccessKey, before.Access);
        stored.BedrockSecretKey = Seal(stored.BedrockSecretKey, before.Secret);
        stored.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        _db.Entry(stored).State = EntityState.Detached;
    }

    private static (string? OpenAi, string? Azure, string? Access, string? Secret) Keys(UserAiSettings s) =>
        (s.OpenAiKey, s.AzureOpenAiKey, s.BedrockAccessKey, s.BedrockSecretKey);

    private string? Seal(string? value, string? stored)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        // Unchanged ciphertext stays; anything the user typed is encrypted, even
        // if it happens to look like ciphertext.
        return value == stored && SecretProtector.IsProtected(value) ? value : _secrets.Protect(value.Trim());
    }

    private string? Reveal(string? stored, string userId)
    {
        if (string.IsNullOrWhiteSpace(stored)) return null;
        var plain = _secrets.UnprotectOrPlain(stored);
        if (plain == null)
            _logger.LogWarning("A saved AI key for user {UserId} could not be decrypted; it has to be entered again", userId);
        return plain;
    }

    /// <summary>
    /// Re-save plaintext keys encrypted. Each update is conditional on the value
    /// just read, so a key saved concurrently is never overwritten. Best effort:
    /// failing to upgrade a row must not stop the user's request.
    /// </summary>
    private async Task EncryptLegacyAsync(UserAiSettings s, CancellationToken ct)
    {
        static bool Legacy(string? v) => !string.IsNullOrWhiteSpace(v) && !SecretProtector.IsProtected(v);
        var (openAi, azure, access, secret) = Keys(s);
        if (!Legacy(openAi) && !Legacy(azure) && !Legacy(access) && !Legacy(secret)) return;

        try
        {
            var row = _db.UserAiSettings.Where(x => x.Id == s.Id);
            if (Legacy(openAi))
            {
                var sealed_ = _secrets.Protect(openAi!);
                await row.Where(x => x.OpenAiKey == openAi).ExecuteUpdateAsync(u => u.SetProperty(x => x.OpenAiKey, sealed_), ct);
            }
            if (Legacy(azure))
            {
                var sealed_ = _secrets.Protect(azure!);
                await row.Where(x => x.AzureOpenAiKey == azure).ExecuteUpdateAsync(u => u.SetProperty(x => x.AzureOpenAiKey, sealed_), ct);
            }
            if (Legacy(access))
            {
                var sealed_ = _secrets.Protect(access!);
                await row.Where(x => x.BedrockAccessKey == access).ExecuteUpdateAsync(u => u.SetProperty(x => x.BedrockAccessKey, sealed_), ct);
            }
            if (Legacy(secret))
            {
                var sealed_ = _secrets.Protect(secret!);
                await row.Where(x => x.BedrockSecretKey == secret).ExecuteUpdateAsync(u => u.SetProperty(x => x.BedrockSecretKey, sealed_), ct);
            }
            _logger.LogInformation("Encrypted the AI keys saved in plaintext for user {UserId}", s.UserId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not re-save AI keys encrypted for user {UserId}", s.UserId);
        }
    }
}
