using System.Net;
using Microsoft.AspNetCore.Diagnostics;

namespace InteractionIntel.Api.Middleware;

/// <summary>
/// The TCP peer address as the socket saw it, captured before forwarded-header
/// processing can rewrite <c>Connection.RemoteIpAddress</c>. Use it for
/// decisions that must not be spoofable by a client-sent X-Forwarded-For
/// (e.g. "is this request really from this machine?").
/// </summary>
public static class RawConnection
{
    private const string ItemKey = "__raw_remote_ip";

    public static IApplicationBuilder UseRawConnectionCapture(this IApplicationBuilder app) =>
        app.Use((ctx, next) =>
        {
            ctx.Items[ItemKey] = ctx.Connection.RemoteIpAddress;
            return next(ctx);
        });

    public static IPAddress? RemoteIp(HttpContext ctx) =>
        ctx.Items.TryGetValue(ItemKey, out var v) && v is IPAddress ip ? ip : ctx.Connection.RemoteIpAddress;

    /// <summary>True only when the socket peer is loopback AND the Host header names this machine.</summary>
    public static bool IsLocalRequest(HttpContext ctx)
    {
        var ip = RemoteIp(ctx);
        if (ip == null || !IPAddress.IsLoopback(ip)) return false;
        // A DNS-rebinding page reaches loopback with its own hostname in Host.
        var host = ctx.Request.Host.Host;
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
               || host == "127.0.0.1"
               || host == "[::1]" || host == "::1";
    }
}

public static class SecurityHeaders
{
    /// <summary>
    /// Baseline response headers. No Content-Security-Policy here: the SPA
    /// loads Google Identity Services, Mermaid, Pixi and inline styles, and a
    /// policy that doesn't break those needs testing against the built app —
    /// left for the frontend/hosting layer. Framing is still denied.
    /// </summary>
    public static IApplicationBuilder UseBaselineSecurityHeaders(this IApplicationBuilder app, IHostEnvironment env) =>
        app.Use((ctx, next) =>
        {
            ctx.Response.OnStarting(() =>
            {
                var h = ctx.Response.Headers;
                h["X-Content-Type-Options"] = "nosniff";
                h["X-Frame-Options"] = "DENY";
                h["Referrer-Policy"] = "strict-origin-when-cross-origin";
                // Google Identity Services uses popups that need window.opener.
                h["Cross-Origin-Opener-Policy"] = "unsafe-none";
                if (!env.IsDevelopment() && ctx.Request.IsHttps)
                    h["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
                return Task.CompletedTask;
            });
            return next(ctx);
        });

    /// <summary>
    /// Last-resort handler: log the exception, return a generic JSON 500.
    /// Never echo exception text — it leaks paths, SQL and hostnames.
    /// </summary>
    public static IApplicationBuilder UseJsonExceptionHandler(this IApplicationBuilder app) =>
        app.UseExceptionHandler(errorApp => errorApp.Run(async ctx =>
        {
            var feature = ctx.Features.Get<IExceptionHandlerFeature>();
            var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("UnhandledException");
            if (feature?.Error is OperationCanceledException && ctx.RequestAborted.IsCancellationRequested)
            {
                ctx.Response.StatusCode = 499;
                return;
            }
            // Every AI provider failed or none is configured: an outage, not a bug.
            // The message is written for the user and carries no provider detail.
            if (feature?.Error is InteractionIntel.Api.Services.AIProviderUnavailableException unavailable)
            {
                logger.LogWarning(unavailable, "AI unavailable on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
                ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                ctx.Response.Headers.RetryAfter = "30";
                await ctx.Response.WriteAsJsonAsync(new { error = unavailable.Message });
                return;
            }
            logger.LogError(feature?.Error, "Unhandled exception on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await ctx.Response.WriteAsJsonAsync(new { error = "An unexpected error occurred." });
        }));
}
