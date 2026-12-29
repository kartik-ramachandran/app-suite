using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace InteractionIntel.Api.Services.Security;

/// <summary>
/// Marks a GET action that authorises itself by verifying a signed URL, so the
/// frontend guard lets it through without a CSRF header. The action must call
/// <see cref="SignedMediaUrls.Verify"/> for callers who are not the owner.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SignedUrlAccessAttribute : Attribute { }

/// <summary>
/// Short-lived signed URLs for a user's stored images, so list endpoints can
/// return an <c>imageUrl</c> instead of inlining megabytes of base64 per item.
///
/// An &lt;img src&gt; cannot send the Authorization header, so the URL itself
/// carries the proof: an expiry and an HMAC over (kind, id, owner, expiry)
/// keyed from Jwt:Key. Image endpoints accept either a valid signature or a
/// normal signed-in request from the owner.
/// </summary>
public sealed class SignedMediaUrls
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(2);
    private readonly byte[] _key;

    public SignedMediaUrls(IConfiguration config)
    {
        var jwtKey = config["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey))
            throw new InvalidOperationException("Jwt:Key must be configured before SignedMediaUrls is created.");
        // A derived key, so a signature here is never a valid JWT signature.
        _key = SHA256.HashData(Encoding.UTF8.GetBytes("media-url:v1:" + jwtKey));
    }

    private string Signature(string kind, int id, string ownerId, long expires)
    {
        var mac = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{kind}\n{id}\n{ownerId}\n{expires}"));
        return WebEncoders.Base64UrlEncode(mac);
    }

    /// <summary><paramref name="path"/> with exp and sig query parameters appended.</summary>
    public string Sign(string path, string kind, int id, string ownerId, TimeSpan? lifetime = null)
    {
        // Rounded up to the next 10 minutes so the URL is stable across nearby
        // list calls and the browser can cache the image.
        var exp = DateTimeOffset.UtcNow.Add(lifetime ?? DefaultLifetime).ToUnixTimeSeconds();
        exp = (exp / 600 + 1) * 600;
        return $"{path}?exp={exp}&sig={Signature(kind, id, ownerId, exp)}";
    }

    public bool Verify(string kind, int id, string ownerId, long exp, string? sig)
    {
        if (string.IsNullOrEmpty(sig) || exp < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return false;
        var expected = Encoding.ASCII.GetBytes(Signature(kind, id, ownerId, exp));
        var given = Encoding.ASCII.GetBytes(sig);
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }
}
