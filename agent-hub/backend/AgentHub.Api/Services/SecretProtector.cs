using System.Security.Cryptography;
using System.Text;

namespace AgentHub.Api.Services;

/// <summary>
/// AES-GCM encryption for third-party credentials at rest (MCP bearer tokens,
/// API keys, calendar OAuth tokens). Authenticated encryption, so a tampered
/// ciphertext fails to decrypt rather than silently returning garbage.
///
/// Key resolution, first match wins (the source used is logged at startup):
///   1. Secrets:MasterKey      base64 32-byte key (env Secrets__MasterKey) — recommended
///   2. Secrets:KeyFile        a key file (legacy name: Secrets:MasterKeyPath);
///                             default "secrets-master.key" in the data directory
///                             (next to the SQLite database — /app/data in Docker),
///                             never inside wwwroot. Generated on first run.
///   3. Development only: an in-memory key, with a warning. In any other
///      environment failing to read or create the key file stops startup —
///      silently using a throwaway key would make every stored credential
///      undecryptable after the next restart.
/// </summary>
public class SecretProtector
{
    private readonly byte[] _key;
    private readonly ILogger<SecretProtector> _logger;
    private const string Prefix = "v1:";

    public string KeySource { get; }

    public SecretProtector(IConfiguration config, ILogger<SecretProtector> logger, IHostEnvironment env)
    {
        _logger = logger;

        var configured = config["Secrets:MasterKey"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            byte[]? bytes = null;
            try { bytes = Convert.FromBase64String(configured.Trim()); } catch (FormatException) { }
            if (bytes is not { Length: 32 })
                throw new InvalidOperationException(
                    "Secrets:MasterKey must be a base64-encoded 32-byte key (e.g. `openssl rand -base64 32`).");
            _key = bytes;
            KeySource = "configuration (Secrets:MasterKey)";
            _logger.LogInformation("Secrets master key: using {Source}.", KeySource);
            return;
        }

        var keyPath = config["Secrets:KeyFile"] ?? config["Secrets:MasterKeyPath"];
        keyPath = string.IsNullOrWhiteSpace(keyPath)
            ? Path.Combine(DataPaths.DataDirectory(config, env), "secrets-master.key")
            : Path.GetFullPath(Path.IsPathRooted(keyPath) ? keyPath : Path.Combine(AppData.Root(env), keyPath));

        // Earlier builds always wrote the key into the content root; keep using
        // it if that is where an existing key lives.
        var legacyPath = Path.Combine(AppData.Root(env), "secrets-master.key");

        foreach (var candidate in new[] { keyPath, legacyPath }.Distinct())
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var bytes = Convert.FromBase64String(File.ReadAllText(candidate).Trim());
                if (bytes.Length != 32) throw new FormatException("not 32 bytes");
                _key = bytes;
                if (candidate != keyPath) TryCopy(candidate, keyPath);
                KeySource = $"key file {candidate}";
                _logger.LogInformation("Secrets master key: using {Source}.", KeySource);
                return;
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                // A present-but-unreadable key must not be silently replaced: that
                // would orphan every credential encrypted with it.
                throw new InvalidOperationException(
                    $"The secrets key file at {candidate} exists but could not be read ({ex.Message}). " +
                    "Fix its permissions/contents, or set Secrets:MasterKey.", ex);
            }
        }

        _key = RandomNumberGenerator.GetBytes(32);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
            File.WriteAllText(keyPath, Convert.ToBase64String(_key));
            TryRestrictPermissions(keyPath);
            KeySource = $"new key file {keyPath}";
            _logger.LogWarning("Secrets master key: generated {Source}. Back it up (or set Secrets:MasterKey) — " +
                               "losing it makes stored credentials unreadable.", KeySource);
        }
        catch (Exception ex)
        {
            if (!env.IsDevelopment())
                throw new InvalidOperationException(
                    $"Could not create the secrets key file at {keyPath}: {ex.Message}. " +
                    "Set Secrets:MasterKey (base64, 32 bytes) or make Secrets:KeyFile writable.", ex);
            KeySource = "in-memory (development only)";
            _logger.LogWarning(ex, "Secrets master key: using an in-memory key — stored credentials will not survive a restart.");
        }
    }

    private void TryCopy(string from, string to)
    {
        try
        {
            if (File.Exists(to)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to);
            TryRestrictPermissions(to);
            _logger.LogInformation("Copied the secrets key from {From} to {To}.", from, to);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not copy the secrets key to {To}; continuing with {From}.", to, from);
        }
    }

    private static void TryRestrictPermissions(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { /* best effort */ }
    }

    /// <summary>True when the value is in this class's encrypted format.</summary>
    public static bool IsProtected(string? value) => value != null && value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// For columns that predate encryption: decrypts protected values and passes
    /// legacy plaintext through unchanged. Returns null only when a protected
    /// value can't be decrypted.
    /// </summary>
    public string? UnprotectOrPlain(string? value) =>
        string.IsNullOrEmpty(value) ? value : IsProtected(value) ? Unprotect(value) : value;
    public string Protect(string plaintext)
    {
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var cipher = new byte[plain.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];

        using var aes = new AesGcm(_key, tag.Length);
        aes.Encrypt(nonce, plain, cipher, tag);

        return Prefix + Convert.ToBase64String(nonce) + ":" +
               Convert.ToBase64String(cipher) + ":" + Convert.ToBase64String(tag);
    }

    /// <summary>Returns null when the value cannot be decrypted (rotated or lost key).</summary>
    public string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue) || !protectedValue.StartsWith(Prefix)) return null;
        try
        {
            var parts = protectedValue.Substring(Prefix.Length).Split(':');
            if (parts.Length != 3) return null;
            var nonce = Convert.FromBase64String(parts[0]);
            var cipher = Convert.FromBase64String(parts[1]);
            var tag = Convert.FromBase64String(parts[2]);
            var plain = new byte[cipher.Length];

            using var aes = new AesGcm(_key, tag.Length);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException)
        {
            return null; // wrong/rotated key or tampered ciphertext
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
