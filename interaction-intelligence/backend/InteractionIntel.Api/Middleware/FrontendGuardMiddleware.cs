using System.Security.Cryptography;
using System.Text;

namespace InteractionIntel.Api.Middleware;

/// <summary>
/// Protects public/anonymous API endpoints from being called by unauthorized frontends.
/// Validates a backend-issued CSRF token and the request origin.
/// Authenticated (JWT) requests bypass this check since the user already proved identity.
/// </summary>
public class FrontendGuardMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<FrontendGuardMiddleware> _logger;
    private readonly string _csrfSecret;
    private readonly HashSet<string> _allowedOrigins;
    private const int TokenMaxAgeSeconds = 24 * 60 * 60; // 24 hours

    public FrontendGuardMiddleware(
        RequestDelegate next,
        ILogger<FrontendGuardMiddleware> logger,
        IConfiguration configuration)
    {
        _next = next;
        _logger = logger;
        _csrfSecret = (configuration["Jwt:Key"] ?? "") + "-csrf";
        // Same list CORS uses (Cors:AllowedOrigins + App:PublicUrl + Vite dev origin),
        // plus any legacy FrontendGuard:AllowedOrigins entries.
        _allowedOrigins = (configuration["Cors:EffectiveOrigins"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(configuration.GetSection("FrontendGuard:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
            .Select(o => o.TrimEnd('/').ToLowerInvariant())
            .ToHashSet();
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Only guard /api/* routes
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            await _next(context);
            return;
        }

        // Skip if the request already has a valid JWT (authenticated users)
        if (context.User?.Identity?.IsAuthenticated == true)
        {
            await _next(context);
            return;
        }

        // Skip for /api/external/* (handled by ApiKeyAuthMiddleware)
        if (context.Request.Path.StartsWithSegments("/api/external"))
        {
            await _next(context);
            return;
        }

        // Skip for auth endpoints (login, signup, csrf-token) so users can sign in
        if (context.Request.Path.StartsWithSegments("/api/auth"))
        {
            await _next(context);
            return;
        }

        // Skip for admin endpoints (admin has its own JWT-based auth)
        if (context.Request.Path.StartsWithSegments("/api/admin"))
        {
            await _next(context);
            return;
        }

        // Skip for our own meeting bot posting a call it was sent to. It has no
        // session and no CSRF token; it authenticates with a token scoped to a
        // single meeting, checked in MeetingBotIngestController.
        if (context.Request.Path.StartsWithSegments("/api/meetings/bot"))
        {
            await _next(context);
            return;
        }

        // Skip for the EMMD public seal key — it is meant to be fetched by anyone
        // (like a JWKS endpoint) so third parties can verify a sealed document.
        if (context.Request.Path.StartsWithSegments("/api/emmd/public-key"))
        {
            await _next(context);
            return;
        }

        // Skip for reads whose URL is itself the credential: an <img> tag can send
        // neither a JWT nor a CSRF header, so the action checks an expiring HMAC
        // in the URL instead (see SignedMediaUrls).
        if (HttpMethods.IsGet(context.Request.Method)
            && context.GetEndpoint()?.Metadata.GetMetadata<InteractionIntel.Api.Services.Security.SignedUrlAccessAttribute>() != null)
        {
            await _next(context);
            return;
        }

        // Guard is disabled if no JWT key is configured (dev without setup)
        if (string.IsNullOrEmpty(_csrfSecret) || _csrfSecret == "-csrf")
        {
            await _next(context);
            return;
        }

        // Validate X-CSRF-Token header
        if (!context.Request.Headers.TryGetValue("X-CSRF-Token", out var csrfHeader)
            || !ValidateCsrfToken(csrfHeader.ToString()))
        {
            _logger.LogWarning(
                "Blocked request to {Path} - missing or invalid CSRF token",
                context.Request.Path);
            context.Response.StatusCode = 403;
            await context.Response.WriteAsJsonAsync(new { error = "Forbidden" });
            return;
        }

        // Validate Origin or Referer. A browser always sends one of them on a
        // state-changing request; for unsafe methods a missing header is no
        // longer waved through (a stripped Referer was the bypass).
        var origin = context.Request.Headers.Origin.FirstOrDefault()
                  ?? context.Request.Headers.Referer.FirstOrDefault();
        var unsafeMethod = !(HttpMethods.IsGet(context.Request.Method)
                             || HttpMethods.IsHead(context.Request.Method)
                             || HttpMethods.IsOptions(context.Request.Method));

        if (string.IsNullOrEmpty(origin))
        {
            if (unsafeMethod)
            {
                _logger.LogWarning("Blocked {Method} {Path} - no Origin or Referer", context.Request.Method, context.Request.Path);
                context.Response.StatusCode = 403;
                await context.Response.WriteAsJsonAsync(new { error = "Forbidden" });
                return;
            }
        }
        else if (_allowedOrigins.Count > 0)
        {
            // Normalize: extract origin from a full referer URL
            if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
            {
                origin = $"{uri.Scheme}://{uri.Host}" +
                         (uri.IsDefaultPort ? "" : $":{uri.Port}");
            }

            if (!_allowedOrigins.Contains(origin.ToLowerInvariant()))
            {
                _logger.LogWarning(
                    "Blocked request to {Path} - disallowed origin {Origin}",
                    context.Request.Path, origin);
                context.Response.StatusCode = 403;
                await context.Response.WriteAsJsonAsync(new { error = "Forbidden" });
                return;
            }
        }

        await _next(context);
    }
    private bool ValidateCsrfToken(string token)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 2) return false;

            if (!long.TryParse(parts[0], out var timestamp)) return false;

            // Check token age
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now - timestamp > TokenMaxAgeSeconds) return false;

            // Verify HMAC signature
            var payload = parts[0];
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_csrfSecret));
            var expectedHash = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));

            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(parts[1]), Encoding.UTF8.GetBytes(expectedHash));
        }
        catch
        {
            return false;
        }
    }
}
