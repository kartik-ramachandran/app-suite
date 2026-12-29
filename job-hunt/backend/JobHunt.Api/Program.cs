using Microsoft.EntityFrameworkCore;
using JobHunt.Api;
using JobHunt.Api.Data;
using JobHunt.Api.Middleware;
using JobHunt.Api.Services;
using JobHunt.Api.Services.Security;
using JobHunt.Api.Startup;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// SQLite (Atrium passes Data Source=<APP_DATA_DIR>/app.db), or PostgreSQL when UsePostgreSQL=true.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
var usePostgreSql = builder.Configuration.GetValue<bool>("UsePostgreSQL");
if (usePostgreSql && !string.IsNullOrEmpty(connectionString))
    builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
else
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseSqlite(connectionString ?? $"Data Source={Path.Combine(AppData.Root(builder.Environment), "app.db")}"));

builder.Services.AddHttpClient();
builder.Services.AddGuardedOutboundHttp(builder.Configuration);
builder.Services.AddScoped<AiClient>();
builder.Services.AddScoped<AtriumUpcoming>();
AppServices.Add(builder.Services);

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

// Schema: Users comes from the EF model (EnsureCreated + SchemaReconciler); the
// app's own tables are raw SQL with IF NOT EXISTS (Data/AppSchema.cs).
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Schema");
    await context.Database.EnsureCreatedAsync();
    await SchemaReconciler.ReconcileAsync(context, log);
    if (context.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
    {
        await context.Database.ExecuteSqlRawAsync("ALTER TABLE \"Users\" ADD COLUMN IF NOT EXISTS \"IsActive\" boolean NOT NULL DEFAULT true");
        await context.Database.ExecuteSqlRawAsync("ALTER TABLE \"Users\" ADD COLUMN IF NOT EXISTS \"TokenVersion\" integer NOT NULL DEFAULT 0");
    }
    await AppSchema.EnsureAsync(context, log);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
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

if (!app.Environment.IsDevelopment())
    app.MapFallbackToFile("index.html");

app.Run();

/// <summary>For WebApplicationFactory in the tests.</summary>
public partial class Program { }
