using Microsoft.EntityFrameworkCore;
using TravelManager.Api.Data;
using TravelManager.Api.Middleware;
using TravelManager.Api.Services;
using TravelManager.Api.Startup;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// SQLite for development, PostgreSQL for production — same switch as the parent app.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
var usePostgreSql = builder.Configuration.GetValue<bool>("UsePostgreSQL");

if (usePostgreSql && !string.IsNullOrEmpty(connectionString))
{
    builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
    Console.WriteLine("📊 Using PostgreSQL database");
}
else
{
    builder.Services.AddDbContext<AppDbContext>(options =>
        options.UseSqlite(connectionString ?? "Data Source=travel.db"));
    Console.WriteLine("📊 Using SQLite database");
}

builder.Services.AddHttpClient();
builder.Services.AddScoped<AzureVisionService>();
builder.Services.AddScoped<IAIService, AIService>();
builder.Services.AddScoped<WebSearchService>();
builder.Services.AddScoped<TravelIntelligenceService>();
builder.Services.AddScoped<FlightPriceService>();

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

// Schema: Users comes from the EF model via EnsureCreated (no migrations in this
// project — the parent's migration chain never replayed from empty either); the
// module tables are raw SQL with IF NOT EXISTS. TravelGuides and the Wardrobe
// tables also self-ensure inside their controllers on first request, same as the
// parent, so a wiped database heals itself.
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await context.Database.EnsureCreatedAsync();
    // EnsureCreated never changes an existing database: add tables/columns the model gained since.
    await SchemaReconciler.ReconcileAsync(context, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaReconciler"));
    // SchemaReconciler is SQLite-only, so an existing PostgreSQL database gets the session columns here.
    if (context.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
    {
        await context.Database.ExecuteSqlRawAsync("ALTER TABLE \"Users\" ADD COLUMN IF NOT EXISTS \"IsActive\" boolean NOT NULL DEFAULT true");
        await context.Database.ExecuteSqlRawAsync("ALTER TABLE \"Users\" ADD COLUMN IF NOT EXISTS \"TokenVersion\" integer NOT NULL DEFAULT 0");
    }

    var isSqlite = context.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) ?? true;
    var createPrefs = isSqlite
        ? "CREATE TABLE IF NOT EXISTS \"UserTravelPrefs\" (\"UserId\" TEXT PRIMARY KEY, \"DietaryPreferences\" TEXT, \"CreatedAt\" TEXT NOT NULL DEFAULT (datetime('now')), \"UpdatedAt\" TEXT NOT NULL DEFAULT (datetime('now')))"
        : "CREATE TABLE IF NOT EXISTS \"UserTravelPrefs\" (\"UserId\" TEXT PRIMARY KEY, \"DietaryPreferences\" TEXT, \"CreatedAt\" TEXT NOT NULL DEFAULT '', \"UpdatedAt\" TEXT NOT NULL DEFAULT '')";
    await context.Database.ExecuteSqlRawAsync(createPrefs);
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

// Fallback for client-side routing in production.
if (!app.Environment.IsDevelopment())
{
    app.MapFallbackToFile("index.html");
}

app.Run();
