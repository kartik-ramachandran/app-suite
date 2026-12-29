using Microsoft.EntityFrameworkCore;
using WardrobeManager.Api.Data;
using WardrobeManager.Api.Middleware;
using WardrobeManager.Api.Services;
using WardrobeManager.Api.Startup;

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
        options.UseSqlite(connectionString ?? "Data Source=wardrobe.db"));
    Console.WriteLine("📊 Using SQLite database");
}

builder.Services.AddHttpClient();
builder.Services.AddScoped<AzureVisionService>();
builder.Services.AddScoped<IAIService, AIService>();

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
// project — the parent's migration chain never replayed from empty either). The
// Wardrobe tables are raw SQL with IF NOT EXISTS that self-ensure inside the
// controller on first request, same as the parent, so a wiped database heals itself.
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
