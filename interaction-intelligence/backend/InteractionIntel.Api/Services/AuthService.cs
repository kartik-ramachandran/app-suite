using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using InteractionIntel.Api.Data;
using InteractionIntel.Api.Models;
using InteractionIntel.Api.Services.Security;

namespace InteractionIntel.Api.Services;

public interface IAuthService
{
    Task<LoginResponse> EmailLoginAsync(string email, string password);
    Task<LoginResponse> RegisterAsync(string email, string password, string name);
    Task<User?> GetUserByIdAsync(string userId);
    Task<bool> UpdateLanguageAsync(string userId, string language);
    string GenerateJwtToken(User user);
    bool TryValidateForRefresh(string token, out string userId, out int tokenVersion, out string error);
    string GetCsrfSecret();

    /// <summary>A fresh login for an already-authenticated user id. Null if the account is gone or disabled.</summary>
    Task<LoginResponse?> IssueLoginForUserAsync(string userId);
    /// <summary>Bumps TokenVersion so every token issued so far stops working.</summary>
    Task RevokeSessionsAsync(string userId);
}

/// <summary>
/// Email/password auth and JWT issuance: the parent app's AuthService without
/// Google/Microsoft sign-in, organisations, referrals and the email flows (the
/// app has no mail server of its own). Template: tools/standalone/templates.
///
/// Every token carries the user's TokenVersion ("tv"); UserSessionValidator
/// refuses a token whose user is disabled or whose version is no longer current.
/// </summary>
public class AuthService : IAuthService
{
    private const string InvalidCredentials = "Invalid email or password. Please check your credentials and try again.";
    private const string DisabledMessage = "This account has been disabled.";

    private readonly PromptDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AuthService> _logger;
    private readonly UserSessionValidator _sessions;

    public AuthService(PromptDbContext context, IConfiguration configuration, ILogger<AuthService> logger, UserSessionValidator sessions)
    {
        _context = context;
        _configuration = configuration;
        _logger = logger;
        _sessions = sessions;
    }

    private static LoginResponse ToResponse(User user, string token) => new()
    {
        Token = token,
        User = new UserDto
        {
            Id = user.Id,
            Email = user.Email,
            Name = user.Name,
            ProfilePicture = user.ProfilePicture,
            Language = user.Language
        }
    };

    public async Task<LoginResponse> EmailLoginAsync(string email, string password)
    {
        var normalised = (email ?? "").Trim().ToLowerInvariant();
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalised);

        if (user == null || string.IsNullOrEmpty(user.PasswordHash) || string.IsNullOrEmpty(password)
            || !SafeVerify(password, user.PasswordHash))
            throw new UnauthorizedAccessException(InvalidCredentials);

        if (!user.IsActive)
            throw new UnauthorizedAccessException(DisabledMessage);

        user.LastLoginAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return ToResponse(user, GenerateJwtToken(user));
    }

    /// <summary>BCrypt.Verify throws on a malformed or empty hash; that must read as "no match", not a 500.</summary>
    public static bool SafeVerify(string password, string? hash)
    {
        if (string.IsNullOrEmpty(hash)) return false;
        try { return BCrypt.Net.BCrypt.Verify(password, hash); }
        catch { return false; }
    }

    public static void ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            throw new InvalidOperationException("Password must be at least 8 characters.");
        if (password.Length > 200)
            throw new InvalidOperationException("Password must be 200 characters or fewer.");
        if (password.Distinct().Count() < 4)
            throw new InvalidOperationException("Password is too simple — use a mix of different characters.");
    }

    private static string ValidateEmail(string? email)
    {
        email = (email ?? "").Trim();
        if (string.IsNullOrWhiteSpace(email))
            throw new InvalidOperationException("Email is required.");
        if (email.Length > 254)
            throw new InvalidOperationException("That email address is too long.");
        try
        {
            var parsed = new System.Net.Mail.MailAddress(email);
            if (parsed.Address != email) throw new FormatException();
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("That email address doesn't look valid.");
        }
        return email;
    }

    public async Task<LoginResponse> RegisterAsync(string email, string password, string name)
    {
        // `required` on a DTO does nothing to a JSON body, so validate everything here.
        email = ValidateEmail(email);
        name = (name ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Name is required.");
        if (name.Length > 100)
            throw new InvalidOperationException("Name must be 100 characters or fewer.");
        ValidatePassword(password);

        var normalised = email.ToLowerInvariant();
        if (await _context.Users.AnyAsync(u => u.Email.ToLower() == normalised))
            throw new InvalidOperationException("User with this email already exists");

        var user = new User
        {
            Id = Guid.NewGuid().ToString(),
            Email = email,
            Name = name,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            CreatedAt = DateTime.UtcNow,
            LastLoginAt = DateTime.UtcNow,
            IsActive = true,
            // No mail server, so nobody could follow a verification link (as in the parent without SMTP).
            EmailVerified = true,
            // Unique in the database, so it can't be left blank.
            ReferralCode = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
        };
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        _logger.LogInformation("New account registered: {UserId}", user.Id);
        return ToResponse(user, GenerateJwtToken(user));
    }

    public async Task<User?> GetUserByIdAsync(string userId) => await _context.Users.FindAsync(userId);

    public async Task<LoginResponse?> IssueLoginForUserAsync(string userId)
    {
        var user = await _context.Users.FindAsync(userId);
        if (user == null || !user.IsActive) return null;
        return ToResponse(user, GenerateJwtToken(user));
    }

    public async Task RevokeSessionsAsync(string userId)
    {
        var user = await _context.Users.FindAsync(userId);
        if (user == null) return;
        user.TokenVersion++;
        await _context.SaveChangesAsync();
        _sessions.Invalidate(userId);
    }

    public async Task<bool> UpdateLanguageAsync(string userId, string language)
    {
        var user = await _context.Users.FindAsync(userId);
        if (user == null) return false;
        user.Language = language;
        await _context.SaveChangesAsync();
        return true;
    }

    public string GenerateJwtToken(User user)
    {
        var jwtKey = _configuration["Jwt:Key"] ?? throw new InvalidOperationException("JWT key not configured");
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)), SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Name, user.Name),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(UserSessionValidator.TokenVersionClaim, user.TokenVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
        // Re-checked against the database on every request (UserSessionValidator).
        if (user.IsAdmin)
            claims.Add(new Claim(ClaimTypes.Role, "Admin"));

        var token = new JwtSecurityToken(
            issuer: _configuration["Jwt:Issuer"] ?? "InteractionIntel",
            audience: _configuration["Jwt:Audience"] ?? "InteractionIntel",
            claims: claims,
            expires: DateTime.UtcNow.AddDays(_configuration.GetValue<int?>("Jwt:ExpiryDays") ?? 30),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>
    /// Validate a token for the purpose of REFRESHING it: accepts an expired one
    /// whose signature, issuer and audience are valid and that expired no longer
    /// ago than Jwt:RefreshGraceDays (default 14). The caller must still check the
    /// user is active and that <paramref name="tokenVersion"/> is current.
    /// </summary>
    public bool TryValidateForRefresh(string token, out string userId, out int tokenVersion, out string error)
    {
        userId = string.Empty;
        tokenVersion = 0;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(token))
        {
            error = "No session token provided.";
            return false;
        }

        var jwtKey = _configuration["Jwt:Key"] ?? throw new InvalidOperationException("JWT key not configured");
        ClaimsPrincipal principal;
        SecurityToken validated;
        try
        {
            principal = new JwtSecurityTokenHandler().ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidIssuer = _configuration["Jwt:Issuer"] ?? "InteractionIntel",
                ValidAudience = _configuration["Jwt:Audience"] ?? "InteractionIntel",
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                ValidateLifetime = false,   // the whole point: allow an expired token
            }, out validated);
        }
        catch
        {
            error = "Invalid session token.";
            return false;
        }

        if (validated is not JwtSecurityToken jwt)
        {
            error = "Malformed session token.";
            return false;
        }

        var graceDays = _configuration.GetValue<int?>("Jwt:RefreshGraceDays") ?? 14;
        if (jwt.ValidTo < DateTime.UtcNow.AddDays(-graceDays))
        {
            error = "Session expired. Please sign in again.";
            return false;
        }

        userId = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                 ?? principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
                 ?? string.Empty;
        if (string.IsNullOrEmpty(userId))
        {
            error = "Session token is missing its user id.";
            return false;
        }

        tokenVersion = UserSessionValidator.ReadTokenVersion(principal);
        return true;
    }

    public string GetCsrfSecret()
    {
        var key = _configuration["Jwt:Key"] ?? throw new InvalidOperationException("JWT key not configured");
        return key + "-csrf";
    }
}
