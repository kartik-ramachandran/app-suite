using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using InteractionIntel.Api.Models;
using InteractionIntel.Api.Services;
using InteractionIntel.Api.Services.Security;

namespace InteractionIntel.Api.Controllers;

/// <summary>
/// Email/password sign-in, session refresh and stream tickets: the parent app's
/// AuthController without OAuth, organisations and the email flows. Template:
/// tools/standalone/templates.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ILogger<AuthController> _logger;
    private readonly OneTimeCodeStore _codes;
    private readonly UserSessionValidator _sessions;

    public AuthController(IAuthService authService, ILogger<AuthController> logger, OneTimeCodeStore codes, UserSessionValidator sessions)
    {
        _authService = authService;
        _logger = logger;
        _codes = codes;
        _sessions = sessions;
    }

    private string? UserId => User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    private static UserDto ToDto(User user) => new()
    {
        Id = user.Id,
        Email = user.Email,
        Name = user.Name,
        ProfilePicture = user.ProfilePicture,
        Language = user.Language
    };

    /// <summary>
    /// A single-use, 60-second ticket for opening an EventSource (which cannot
    /// send an Authorization header). Pass it as ?ticket= on the stream URL.
    /// </summary>
    [Authorize]
    [HttpPost("stream-ticket")]
    public IActionResult StreamTicket()
    {
        var userId = UserId;
        if (string.IsNullOrEmpty(userId)) return Unauthorized();
        return Ok(new { ticket = _codes.Issue(OneTimeCodeStore.StreamTicket, userId) });
    }

    [HttpGet("csrf-token")]
    public ActionResult GetCsrfToken()
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_authService.GetCsrfSecret()));
        var hash = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}")));
        return Ok(new { token = $"{timestamp}.{hash}" });
    }

    [EnableRateLimiting("auth")]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] EmailLoginRequest request)
    {
        try
        {
            return Ok(await _authService.EmailLoginAsync(request.Email, request.Password));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Email login failed");
            return StatusCode(500, new { error = "Authentication failed" });
        }
    }

    [EnableRateLimiting("auth")]
    [HttpPost("register")]
    public async Task<ActionResult<LoginResponse>> Register([FromBody] RegisterRequest request)
    {
        try
        {
            return Ok(await _authService.RegisterAsync(request.Email, request.Password, request.Name));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Registration failed");
            return StatusCode(500, new { error = "Registration failed" });
        }
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> GetCurrentUser()
    {
        if (UserId is not { } userId) return Unauthorized();
        var user = await _authService.GetUserByIdAsync(userId);
        return user == null ? NotFound() : Ok(ToDto(user));
    }

    [Authorize]
    [HttpPut("language")]
    public async Task<ActionResult> UpdateLanguage([FromBody] UpdateLanguageRequest request)
    {
        if (UserId is not { } userId) return Unauthorized();
        var supported = new[] { "en", "es", "fr", "de", "pt-BR", "ar", "hi", "ja" };
        if (!supported.Contains(request.Language)) return BadRequest(new { error = "Unsupported language" });
        await _authService.UpdateLanguageAsync(userId, request.Language);
        return Ok(new { language = request.Language });
    }

    // AllowAnonymous (not [Authorize]) so an already-expired token can still be
    // refreshed: it is validated by hand, ignoring lifetime, and accepted only
    // within the grace window — and only while the account is active and the
    // token's version is current.
    [AllowAnonymous]
    [EnableRateLimiting("session")]
    [HttpPost("refresh-token")]
    public async Task<ActionResult<LoginResponse>> RefreshToken()
    {
        var header = Request.Headers.Authorization.FirstOrDefault();
        var token = header != null && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header["Bearer ".Length..].Trim()
            : null;
        if (string.IsNullOrEmpty(token))
            return Unauthorized(new { message = "No session token provided." });

        if (!_authService.TryValidateForRefresh(token, out var userId, out var tokenVersion, out var error))
            return Unauthorized(new { message = error });

        var user = await _authService.GetUserByIdAsync(userId);
        if (user == null) return NotFound();

        if (!user.IsActive || user.TokenVersion != tokenVersion)
        {
            _sessions.Invalidate(user.Id);
            return Unauthorized(new { message = "Session ended. Please sign in again." });
        }

        return Ok(new LoginResponse { Token = _authService.GenerateJwtToken(user), User = ToDto(user) });
    }
}
