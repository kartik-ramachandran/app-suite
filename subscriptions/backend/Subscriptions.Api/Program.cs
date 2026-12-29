using Microsoft.EntityFrameworkCore;
using Subscriptions.Api;
using Subscriptions.Api.Data;
using Subscriptions.Api.Middleware;
using Subscriptions.Api.Services;
using Subscriptions.Api.Startup;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

// SQLite: Atrium passes ConnectionStrings__DefaultConnection (app.db in APP_DATA_DIR).
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
    connectionString = $"Data Source={Path.Combine(AppData.Root(builder.Configuration, builder.Environment), "app.db")}";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

builder.Services.AddScoped<AiText>();
builder.Services.AddScoped<Subscriptions.Api.Features.SubscriptionStore>();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 11 * 1024 * 1024);
// Startup/SecurityServiceCollectionExtensions.cs: sign-in, session checks, rate limits, CORS.
builder.Services
    .AddAppAuthentication(builder.Configuration, builder.Environment)
    .AddAppRateLimiting()
    .AddAppCors(builder.Configuration);

var app = builder.Build();

// Local mode (no sign-in) is loopback-only; this guard enforces it. No-op when off.
app.UseLocalModeGuard();
app.UseConfiguredForwardedHeaders();
app.UseJsonExceptionHandler();
app.UseBaselineSecurityHeaders(app.Environment);

// Schema: Users from the EF model (EnsureCreated + SchemaReconciler for later
// columns); the app's own tables are raw SQL with IF NOT EXISTS (AppSchema).
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await context.Database.EnsureCreatedAsync();
    await SchemaReconciler.ReconcileAsync(context, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaReconciler"));
    await AppSchema.EnsureAsync(context);
}

if (!app.Environment.IsDevelopment())
{
    // Serve the built frontend from wwwroot in production.
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.UseCors(SecurityServiceCollectionExtensions.CorsPolicy);

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();
app.UseMiddleware<FrontendGuardMiddleware>();
app.MapControllers();

// Fallback for client-side routing in production.
if (!app.Environment.IsDevelopment())
{
    app.MapFallbackToFile("index.html");
}

app.Run();

/// <summary>Visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program { }
