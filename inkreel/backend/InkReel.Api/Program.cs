using Microsoft.EntityFrameworkCore;
using InkReel.Api.Data;
using InkReel.Api.Middleware;
using InkReel.Api.Services;
using InkReel.Api.Startup;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Document uploads for video generation: up to ~45 MB per request.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 48_000_000);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 48_000_000;
});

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
        options.UseSqlite(connectionString ?? "Data Source=inkreel.db"));
    Console.WriteLine("📊 Using SQLite database");
}

builder.Services.AddHttpClient();
builder.Services.AddScoped<AzureVisionService>();
builder.Services.AddScoped<WebSearchService>();

// Video pipeline: extract → script → narrate → render slides → ffmpeg.
builder.Services.AddScoped<DocumentExtractor>();
builder.Services.AddScoped<VideoScriptService>();
builder.Services.AddScoped<SpeechService>();
builder.Services.AddScoped<SlideRenderService>();
builder.Services.AddScoped<VideoJobStore>();
builder.Services.AddSingleton<VideoQueue>();
builder.Services.AddHostedService<VideoRenderWorker>();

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

// Schema: Users comes from the EF model via EnsureCreated (no migrations); the
// module tables (InklingDocs, VideoJobs) are raw SQL with IF NOT EXISTS and
// self-ensure on first use, so a wiped database heals itself.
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
    await scope.ServiceProvider.GetRequiredService<VideoJobStore>().EnsureAsync();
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
