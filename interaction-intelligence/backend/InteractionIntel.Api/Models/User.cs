namespace InteractionIntel.Api.Models;

public class User
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Email { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? PasswordHash { get; set; }
    public string? GoogleId { get; set; }
    public string? ProfilePicture { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastLoginAt { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsAdmin { get; set; } = false;
    public string Language { get; set; } = "en";
    public string ReferralCode { get; set; } = string.Empty;
    public string? ReferredBy { get; set; }
    public bool DigestEnabled { get; set; } = false;

    // ── Session and identity hygiene ─────────────────────────────────────────

    /// <summary>
    /// Stamped into every JWT as the "tv" claim and checked on each request.
    /// Bumping it (password change/reset, account disabled) revokes every
    /// token issued before.
    /// </summary>
    public int TokenVersion { get; set; }

    /// <summary>
    /// Whether this address is known to belong to the account holder. SSO
    /// logins only auto-link to an existing account when both sides are verified.
    /// Existing accounts were grandfathered as verified by the migration.
    /// </summary>
    public bool EmailVerified { get; set; }

    /// <summary>SHA-256 (hex) of the outstanding email-verification token.</summary>
    public string? EmailVerificationTokenHash { get; set; }
    public DateTime? EmailVerificationExpiresAt { get; set; }

    /// <summary>Stable Microsoft identity: "{tid}:{oid}" from the id_token.</summary>
    public string? MicrosoftSubject { get; set; }


    // ── Manual book-reader grant ──────────────────────────────────────────────
    //
    // Set by an admin after arranging payment out of band. Deliberately kept
    // off the organisation plan: this is one person paying for one thing, and
    // promoting them to a paid ORG would silently unlock every other paid
    // module too.

    /// <summary>
    /// When the manual grant expires. Null means no grant. An expiry rather
    /// than a flag, because a lapsed arrangement should close by itself - a
    /// boolean would leave someone on the paid tier forever once forgotten.
    /// </summary>
    public DateTime? BookGrantExpiresAt { get; set; }

    /// <summary>Books this user may upload in total while the grant is live.</summary>
    public int? BookGrantLimit { get; set; }

    /// <summary>Free-text note: who arranged it, what they paid, when.</summary>
    public string? BookGrantNote { get; set; }
    public DateTime? DigestLastSentAt { get; set; }

    // Navigation property
    public ICollection<Prompt> Prompts { get; set; } = new List<Prompt>();
}
