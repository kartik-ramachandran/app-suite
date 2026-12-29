using Microsoft.AspNetCore.Diagnostics;

namespace ContractExplainer.Api.Middleware;

public static class SecurityHeaders
{
    /// <summary>
    /// Baseline response headers, the parent app's. No Content-Security-Policy:
    /// the screens use inline styles and load web fonts, and a policy that
    /// doesn't break those needs testing against the built app. Framing is denied.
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
                h["Cross-Origin-Opener-Policy"] = "same-origin";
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
            // A body the server couldn't read (missing, malformed, too large) is the caller's mistake.
            if (feature?.Error is BadHttpRequestException bad)
            {
                logger.LogWarning(bad, "Bad request on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
                ctx.Response.StatusCode = bad.StatusCode;
                await ctx.Response.WriteAsJsonAsync(new { error = "The request couldn't be read." });
                return;
            }
            logger.LogError(feature?.Error, "Unhandled exception on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await ctx.Response.WriteAsJsonAsync(new { error = "An unexpected error occurred." });
        }));
}
