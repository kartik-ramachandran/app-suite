using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using InteractionIntel.Api.Data;
using InteractionIntel.Api.Models;
using InteractionIntel.Api.Services;

namespace InteractionIntel.Api.Middleware;

/// <summary>
/// Local mode: no sign-in, for running this app on your own machine with your
/// own AI keys. One owner account is created on first use and the app opens
/// straight into it.
///
/// Turn on with LocalMode:Enabled = true (env LocalMode__Enabled=true).
///
/// What is enforced here, in code (none of it is configurable away):
///   • The app refuses to START if local mode is on and it is listening on
///     anything other than a loopback address (localhost / 127.0.0.1 / ::1).
///   • Every request is refused (403) unless ALL of these hold:
///       – the TCP peer is a loopback address;
///       – the Host header is localhost / 127.0.0.1 / [::1] with one of this
///         app's own ports (defeats DNS rebinding: a page on evil.example that
///         re-points its name at 127.0.0.1 still sends Host: evil.example);
///       – no proxy/forwarding header is present (X-Forwarded-*, Forwarded,
///         X-Real-IP, …). Reverse proxies and tunnels (ngrok, cloudflared, an
///         nginx in front) add these, so their traffic is refused even though
///         it reaches the app from loopback;
///       – an Origin header, when sent, is this app's own localhost origin;
///       – the browser does not mark the request Sec-Fetch-Site: cross-site.
///   • POST /api/auth/local-session also needs the header X-Local-Session: 1,
///     which a cross-site HTML form cannot send and a cross-site fetch can't
///     send without a CORS preflight this app refuses.
/// What it can't stop: another program running as you on this machine, or a
/// tunnel that strips every forwarding header and rewrites Host. Don't run one
/// in front of an app in local mode.
///
/// "This app's own ports" = the ports Kestrel listens on, plus the ports of any
/// loopback origin in LocalMode:AllowedOrigins, FrontendGuard:AllowedOrigins or
/// Cors:AllowedOrigins, plus this app's own Vite dev-server port (DevFrontendPorts).
/// With local mode off, nothing here does anything and sign-in works as normal.
/// </summary>
public static class LocalMode
{
    public const string OwnerEmail = "owner@local.invalid";
    public const string SessionHeader = "X-Local-Session";

    public static bool IsEnabled(IConfiguration c) => c.GetValue<bool>("LocalMode:Enabled");

    /// <summary>Headers that mean "a proxy or tunnel relayed this request".</summary>
    internal static readonly string[] ForwardingHeaders =
    {
        "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Forwarded-Port",
        "X-Forwarded-Prefix", "X-Forwarded-Server", "Forwarded", "X-Real-IP", "X-Original-For",
        "X-Original-Host", "X-Client-IP", "CF-Connecting-IP", "True-Client-IP", "X-ProxyUser-Ip",
        "Via",
    };

    /// <summary>This app's own dev-server port(s) (frontend/vite.config.ts), filled in by local_mode.py.</summary>
    internal static readonly int[] DevFrontendPorts = { 5290 };

    private static readonly string[] OriginConfigSections =
        { "LocalMode:AllowedOrigins", "FrontendGuard:AllowedOrigins", "Cors:AllowedOrigins" };

    /// <summary>Registers the loopback guard. Call straight after builder.Build(), before anything else.</summary>
    public static void UseLocalModeGuard(this WebApplication app)
    {
        if (!IsEnabled(app.Configuration)) return;

        // Refuse to start on a public address.
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            var addresses = ServerAddresses(app);
            var exposed = addresses.Where(a => !IsLoopbackAddress(a)).ToList();
            if (exposed.Count == 0)
            {
                app.Logger.LogWarning("LOCAL MODE: no sign-in, owner account only, loopback only ({Addresses}).",
                    string.Join(", ", addresses));
                return;
            }
            app.Logger.LogCritical(
                "LOCAL MODE refused: the app is listening on {Addresses}. Local mode removes sign-in, so it only "
                + "runs on localhost. Listen on http://localhost:<port>, or turn LocalMode:Enabled off.",
                string.Join(", ", exposed));
            Environment.ExitCode = 1;
            app.Lifetime.StopApplication();
        });

        // Ports from configuration are fixed; Kestrel's own ports are only known once it has started.
        var configuredPorts = ConfiguredOriginPorts(app.Configuration);
        HashSet<int>? allowedPorts = null;

        app.Use(async (ctx, next) =>
        {
            allowedPorts ??= BuildAllowedPorts(ServerAddresses(app), configuredPorts);
            var refusal = Check(ctx.Request.Headers, ctx.Connection.RemoteIpAddress, ctx.Request.Method,
                ctx.Request.Path, allowedPorts);
            if (refusal != null)
            {
                app.Logger.LogWarning("LOCAL MODE refused {Method} {Path}: {Reason}", ctx.Request.Method,
                    ctx.Request.Path.Value, refusal);
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new { error = "This app is in local mode and only answers its own pages on this machine." });
                return;
            }
            await next();
        });
    }

    private static List<string> ServerAddresses(WebApplication app) =>
        app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses.ToList() ?? new List<string>();

    internal static HashSet<int> ConfiguredOriginPorts(IConfiguration configuration)
    {
        var ports = new HashSet<int>(DevFrontendPorts);
        foreach (var section in OriginConfigSections)
        {
            foreach (var origin in configuration.GetSection(section).Get<string[]>() ?? Array.Empty<string>())
            {
                if (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && IsLoopbackHost(uri.Host))
                    ports.Add(uri.Port);
            }
        }
        return ports;
    }

    internal static HashSet<int> BuildAllowedPorts(IEnumerable<string> serverAddresses, IEnumerable<int> configuredPorts)
    {
        var ports = new HashSet<int>(configuredPorts);
        foreach (var address in serverAddresses)
        {
            if (Uri.TryCreate(address.Replace("://+", "://wildcard").Replace("://*", "://wildcard"), UriKind.Absolute, out var uri))
                ports.Add(uri.Port);
        }
        return ports;
    }

    /// <summary>Returns why the request is refused, or null to let it through.</summary>
    internal static string? Check(IHeaderDictionary headers, IPAddress? remote, string method, PathString path,
        IReadOnlySet<int> allowedPorts)
    {
        if (remote == null || !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote))
            return "client is not on this machine";

        foreach (var h in ForwardingHeaders)
            if (headers.ContainsKey(h)) return $"proxy header {h} present";

        // Host: must name loopback, with one of our ports. HTTP/1.1 always sends it;
        // Kestrel maps HTTP/2's :authority onto it.
        var host = headers.Host.ToString();
        if (!TrySplitHostPort(host, out var hostName, out var hostPort) || !IsLoopbackHost(hostName))
            return $"Host '{host}' is not localhost";
        if (hostPort is int hp && !allowedPorts.Contains(hp))
            return $"Host port {hp} is not this app's";

        if (headers.TryGetValue("Origin", out var originValues))
        {
            var origin = originValues.ToString();
            if (!IsAllowedOrigin(origin, allowedPorts)) return $"Origin '{origin}' is not this app";
        }

        if (string.Equals(headers["Sec-Fetch-Site"].ToString(), "cross-site", StringComparison.OrdinalIgnoreCase))
            return "cross-site request";

        if (HttpMethods.IsPost(method)
            && path.Equals("/api/auth/local-session", StringComparison.OrdinalIgnoreCase)
            && headers[SessionHeader].ToString() != "1")
            return $"{SessionHeader} header missing";

        return null;
    }

    internal static bool IsAllowedOrigin(string origin, IReadOnlySet<int> allowedPorts)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;   // includes "null"
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query)) return false;
        return IsLoopbackHost(uri.Host) && allowedPorts.Contains(uri.Port);
    }

    internal static bool TrySplitHostPort(string hostHeader, out string host, out int? port)
    {
        host = ""; port = null;
        if (string.IsNullOrWhiteSpace(hostHeader)) return false;
        if (!Uri.TryCreate("http://" + hostHeader.Trim(), UriKind.Absolute, out var uri)) return false;
        // Reject anything that isn't just host[:port] (userinfo, path, …).
        if (uri.UserInfo.Length > 0 || uri.PathAndQuery != "/") return false;
        host = uri.Host;
        if (!uri.IsDefaultPort || hostHeader.TrimEnd().EndsWith(":80")) port = uri.Port;
        return true;
    }

    /// <summary>Exactly localhost / 127.0.0.1 / [::1] (any 127.x address). Not *.localhost, not 0.0.0.0.</summary>
    internal static bool IsLoopbackHost(string host)
    {
        host = host.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }

    internal static bool IsLoopbackAddress(string address)
    {
        // Kestrel reports e.g. http://localhost:5320, http://127.0.0.1:5320, http://[::]:5320, http://+:80
        if (!Uri.TryCreate(address.Replace("://+", "://wildcard").Replace("://*", "://wildcard"), UriKind.Absolute, out var uri))
            return false;
        return IsLoopbackHost(uri.Host);
    }
}

[ApiController]
[Route("api/auth")]
public class LocalSessionController : ControllerBase
{
    private readonly IConfiguration _configuration;
    private readonly IAuthService _auth;
    private readonly PromptDbContext _db;
    private readonly ILogger<LocalSessionController> _logger;

    public LocalSessionController(IConfiguration configuration, IAuthService auth, PromptDbContext db, ILogger<LocalSessionController> logger)
    {
        _configuration = configuration;
        _auth = auth;
        _db = db;
        _logger = logger;
    }

    /// <summary>Lets the frontend decide whether to show the sign-in page at all.</summary>
    [AllowAnonymous]
    [HttpGet("mode")]
    public IActionResult Mode() => Ok(new { localMode = LocalMode.IsEnabled(_configuration) });

    /// <summary>
    /// Local mode only: returns a session for the single owner account, creating
    /// it on first use. The owner has no password, so it can never be signed in to
    /// through the normal login, even if local mode is later turned off. Requests
    /// only reach here past LocalMode.UseLocalModeGuard (loopback, own Host and
    /// Origin, no proxy headers, X-Local-Session: 1); the header is re-checked here
    /// in case the guard is ever registered after this endpoint.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("local-session")]
    public async Task<IActionResult> LocalSession()
    {
        if (!LocalMode.IsEnabled(_configuration)) return NotFound();
        if (Request.Headers[LocalMode.SessionHeader].ToString() != "1")
            return StatusCode(403, new { error = $"{LocalMode.SessionHeader} header required." });

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == LocalMode.OwnerEmail);
        if (user == null)
        {
            var name = (_configuration["LocalMode:OwnerName"] ?? "").Trim();
            user = new User
            {
                Id = Guid.NewGuid().ToString(),
                Email = LocalMode.OwnerEmail,
                Name = name.Length is > 0 and <= 100 ? name : "Owner",
                PasswordHash = null,
                CreatedAt = DateTime.UtcNow,
                LastLoginAt = DateTime.UtcNow,
                IsActive = true,
                ReferralCode = "LOCAL-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
            };
            _db.Users.Add(user);
            _logger.LogInformation("Local mode: created the owner account.");
        }
        else
        {
            user.LastLoginAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();

        return Ok(new LoginResponse
        {
            Token = _auth.GenerateJwtToken(user),
            User = new UserDto { Id = user.Id, Email = user.Email, Name = user.Name },
        });
    }
}
