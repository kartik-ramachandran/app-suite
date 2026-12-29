using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using MeetingManager.Api.Services;
using MeetingManager.Api.Services.Security;

namespace MeetingManager.Api.Startup;

public static class SecurityServiceCollectionExtensions
{
    public const string CorsPolicy = "AllowReactApp";

    /// <summary>
    /// JWT bearer authentication, session validation, stream tickets and the
    /// guarded outbound HTTP client.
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
        var jwtIssuer = config["Jwt:Issuer"] ?? "MeetingManager";
        var jwtAudience = config["Jwt:Audience"] ?? "MeetingManager";

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddSingleton<SecretProtector>();
        services.AddSingleton<OneTimeCodeStore>();
        services.AddSingleton<UserSessionValidator>();
        services.AddSingleton<SignedMediaUrls>();

        // Every fetch of a user/model-influenced URL goes through this client: it refuses
        // private, loopback and metadata addresses at connect time (DNS-rebinding safe).
        services.AddHttpClient();
        OutboundHttp.AddGuardedOutboundHttp(services, config);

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
                    // Browser EventSource (SSE) can't send an Authorization header.
                    // The client trades its JWT for a single-use 60-second ticket
                    // (POST /api/auth/stream-ticket) and opens the stream with
                    // ?ticket=. JWTs in query strings are not accepted anywhere.
                    OnMessageReceived = ctx =>
                    {
                        var ticket = ctx.Request.Query["ticket"].ToString();
                        if (string.IsNullOrEmpty(ticket) || !HttpMethods.IsGet(ctx.Request.Method))
                            return Task.CompletedTask;

                        var store = ctx.HttpContext.RequestServices.GetRequiredService<OneTimeCodeStore>();
                        if (store.TryRedeem(OneTimeCodeStore.StreamTicket, ticket, out var userId))
                        {
                            var identity = new ClaimsIdentity(new[]
                            {
                                new Claim(ClaimTypes.NameIdentifier, userId),
                                new Claim("auth_method", "stream-ticket"),
                            }, "StreamTicket");
                            ctx.Principal = new ClaimsPrincipal(identity);
                            ctx.Success();
                        }
                        else
                        {
                            ctx.Fail("Invalid or expired stream ticket.");
                        }
                        return Task.CompletedTask;
                    },

                    // A valid signature is not enough: the account must still be
                    // active and the token's version current (bumped by password
                    // change/reset and by an admin disabling the account).
                    OnTokenValidated = async ctx =>
                    {
                        var principal = ctx.Principal;
                        var userId = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                                     ?? principal?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value;
                        var sessions = ctx.HttpContext.RequestServices.GetRequiredService<UserSessionValidator>();
                        var version = UserSessionValidator.ReadTokenVersion(principal!);
                        var claimsAdmin = principal?.IsInRole("Admin") == true;
                        if (!await sessions.IsValidAsync(userId, version, claimsAdmin, ctx.HttpContext.RequestAborted))
                            ctx.Fail("Session is no longer valid.");
                    },
                };
            });

        services.AddAuthorization();
        return services;
    }

    /// <summary>
    /// Every named policy is PARTITIONED: one bucket per signed-in user, falling
    /// back to the client IP for anonymous callers (they used to be single global
    /// buckets, so one script could exhaust the quota for everyone).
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
            // Expensive AI media generation: 100 per hour per user.
            options.AddPolicy("media", context => RateLimitPartition.GetTokenBucketLimiter(
                PartitionKey(context), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 100,
                    TokensPerPeriod = 100,
                    ReplenishmentPeriod = TimeSpan.FromHours(1),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 2,
                }));

            // AI generation: 1000 per hour per user, bursts allowed.
            options.AddPolicy("ai-generation", context => RateLimitPartition.GetTokenBucketLimiter(
                PartitionKey(context), _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 1000,
                    TokensPerPeriod = 1000,
                    ReplenishmentPeriod = TimeSpan.FromHours(1),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 10,
                }));

            // General API, per user. A single page makes up to ten calls, so this
            // stops runaway scripts without catching someone clicking around; the
            // AI endpoints have their own, much tighter limit.
            options.AddPolicy("general", context => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(context), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 600,
                    Window = TimeSpan.FromMinutes(1),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 10,
                }));

            // Sign-in, registration, reset and code exchange: brute-force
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

            // Overall ceiling, per user or per IP. Above "general", or that limit
            // could never apply. Nothing is queued: a queued page load looks like a
            // hung site.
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
    /// Config-driven CORS: Cors:AllowedOrigins, plus App:PublicUrl and the Vite
    /// dev origin. The effective list is written to Cors:EffectiveOrigins for
    /// the frontend guard.
    /// </summary>
    public static IServiceCollection AddAppCors(this IServiceCollection services, ConfigurationManager config)
    {
        static string? OriginOf(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : null;

        var publicOrigin = OriginOf(AppUrls.PublicUrl(config));
        var allowedOrigins = (config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
            .Concat(new[] { "http://localhost:5289", "http://localhost:5339", publicOrigin })
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .Select(o => o!.TrimEnd('/'))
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
    /// loopback). Trusting it from anyone let a client pick its own IP.
    /// </summary>
    public static ForwardedHeadersOptions BuildForwardedHeadersOptions(IConfiguration config)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = config.GetValue("ForwardedHeaders:ForwardLimit", 1),
        };
        if (config.GetValue("ForwardedHeaders:Enabled", false))
        {
            foreach (var proxy in config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? Array.Empty<string>())
                if (System.Net.IPAddress.TryParse(proxy, out var ip)) options.KnownProxies.Add(ip);
            foreach (var network in config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? Array.Empty<string>())
                if (System.Net.IPNetwork.TryParse(network, out var net)) options.KnownIPNetworks.Add(net);
            // With nothing configured the defaults (127.0.0.1/8 and ::1) remain.
        }
        return options;
    }
}
