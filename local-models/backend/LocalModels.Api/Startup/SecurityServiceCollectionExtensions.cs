using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using LocalModels.Api.Services;
using LocalModels.Api.Services.Security;

namespace LocalModels.Api.Startup;

public static class SecurityServiceCollectionExtensions
{
    public const string CorsPolicy = "AllowReactApp";

    /// <summary>
    /// JWT bearer authentication and session validation.
    ///
    /// The signing key is deliberately NOT defaulted to a constant: a well-known
    /// fallback in a public repo lets anyone mint tokens for a deployment whose
    /// operator forgot to set one. Production refuses to start without one;
    /// development generates a random key per run. It is written back into
    /// configuration so every consumer (AuthService included) reads the same value.
    /// </summary>
    public static IServiceCollection AddAppAuthentication(this IServiceCollection services, ConfigurationManager config, IHostEnvironment env)
    {
        var jwtKey = config["Jwt:Key"];
        if (string.IsNullOrWhiteSpace(jwtKey))
        {
            if (env.IsProduction())
                throw new InvalidOperationException(
                    "Jwt:Key is not configured. Set the Jwt__Key environment variable to a random secret "
                    + "of at least 32 characters. See appsettings.example.json.");

            jwtKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
            config["Jwt:Key"] = jwtKey;
            Console.WriteLine("⚠️  Jwt:Key not set - generated a random development key. "
                            + "Tokens will not survive a restart. Set Jwt__Key to fix.");
        }
        var jwtIssuer = config["Jwt:Issuer"] ?? "LocalModels";
        var jwtAudience = config["Jwt:Audience"] ?? "LocalModels";

        services.AddScoped<IAuthService, AuthService>();
        services.AddMemoryCache();
        services.AddSingleton<UserSessionValidator>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwtIssuer,
                    ValidAudience = jwtAudience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                };

                options.Events = new JwtBearerEvents
                {
                    // A valid signature is not enough: the account must still be
                    // active and the token's version current (bumped by a password
                    // change). JWTs in query strings are not accepted anywhere.
                    OnTokenValidated = async ctx =>
                    {
                        var principal = ctx.Principal;
                        var userId = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                                     ?? principal?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value;
                        var sessions = ctx.HttpContext.RequestServices.GetRequiredService<UserSessionValidator>();
                        var version = UserSessionValidator.ReadTokenVersion(principal!);
                        if (!await sessions.IsValidAsync(userId, version, ctx.HttpContext.RequestAborted))
                            ctx.Fail("Session is no longer valid.");
                    },
                };
            });

        services.AddAuthorization();
        return services;
    }

    /// <summary>
    /// Every policy is PARTITIONED: one bucket per signed-in user, falling back
    /// to the client IP for anonymous callers. Nothing is queued anywhere: a
    /// queued page load looks like a hung app, so an excess request gets a 429.
    /// </summary>
    public static IServiceCollection AddAppRateLimiting(this IServiceCollection services)
    {
        static string PartitionKey(HttpContext context)
        {
            var userId = context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrEmpty(userId)) return "u:" + userId;
            return "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        }

        services.AddRateLimiter(options =>
        {
            // Model downloads: 30 an hour per user (each can be gigabytes).
            options.AddPolicy("model-pull", context => RateLimitPartition.GetTokenBucketLimiter(
                PartitionKey(context), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 30,
                    TokensPerPeriod = 30,
                    ReplenishmentPeriod = TimeSpan.FromHours(1),
                    QueueLimit = 0,
                }));

            // Test prompts: 240 an hour per user.
            options.AddPolicy("model-try", context => RateLimitPartition.GetTokenBucketLimiter(
                PartitionKey(context), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 240,
                    TokensPerPeriod = 240,
                    ReplenishmentPeriod = TimeSpan.FromHours(1),
                    QueueLimit = 0,
                }));

            // Sign-in, registration and password change: brute-force
            // resistance, always per client IP (the caller is usually anonymous).
            options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            // Session refresh needs a validly signed token, so there is nothing to
            // brute-force, and everyone behind one office IP refreshes: it must
            // not compete with the sign-in limit above.
            options.AddPolicy("session", context => RateLimitPartition.GetFixedWindowLimiter(
                "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 300,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));

            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.StatusCode = 429;
                await context.HttpContext.Response.WriteAsJsonAsync(new
                {
                    error = "rate_limit_exceeded",
                    message = "Too many requests. Please try again later.",
                    retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                        ? retryAfter.ToString()
                        : "60 seconds",
                }, cancellationToken: cancellationToken);
            };

            // Everything else: an overall ceiling, per user or per IP. A single page
            // makes several calls, so this only stops runaway scripts.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetTokenBucketLimiter(PartitionKey(context), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 1200,
                    TokensPerPeriod = 1200,
                    ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });
        return services;
    }

    /// <summary>
    /// Config-driven CORS: FrontendGuard:AllowedOrigins, plus this app's own Vite
    /// dev origin and backend origin. The effective list is written to
    /// Cors:EffectiveOrigins for the frontend guard.
    /// </summary>
    public static IServiceCollection AddAppCors(this IServiceCollection services, ConfigurationManager config)
    {
        var allowedOrigins = (config.GetSection("FrontendGuard:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
            .Concat(new[] { "http://localhost:5314", "http://localhost:5364" })
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .Select(o => o.Trim().TrimEnd('/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        config["Cors:EffectiveOrigins"] = string.Join(",", allowedOrigins);

        services.AddCors(options => options.AddPolicy(CorsPolicy, policy =>
            policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
        return services;
    }

    /// <summary>
    /// X-Forwarded-For is honoured only when ForwardedHeaders:Enabled=true, and
    /// then only from ForwardedHeaders:KnownProxies / KnownNetworks (default:
    /// loopback). Trusting it from anyone lets a client pick its own IP and so
    /// dodge the per-IP sign-in limit.
    /// </summary>
    public static IApplicationBuilder UseConfiguredForwardedHeaders(this WebApplication app)
    {
        var config = app.Configuration;
        if (!config.GetValue("ForwardedHeaders:Enabled", false)) return app;

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = config.GetValue("ForwardedHeaders:ForwardLimit", 1),
        };
        foreach (var proxy in config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? Array.Empty<string>())
            if (System.Net.IPAddress.TryParse(proxy, out var ip)) options.KnownProxies.Add(ip);
        foreach (var network in config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? Array.Empty<string>())
            if (System.Net.IPNetwork.TryParse(network, out var net)) options.KnownIPNetworks.Add(net);
        return app.UseForwardedHeaders(options);
    }
}
