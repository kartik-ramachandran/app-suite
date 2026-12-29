using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using BackupRestore.Api.Backup;
using BackupRestore.Api.Data;
using BackupRestore.Api.Middleware;
using BackupRestore.Api.Startup;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
// Each SQL command at Information floods the log Atrium shows; keep warnings and errors.
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);

// Atrium passes APP_DATA_DIR (this app's folder in its data root) and the
// connection string for app.db inside it. Run by hand, both default to ./app-data.
var atrium = new AtriumData(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(atrium);
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString) || connectionString.Trim() == "Data Source=app.db")
    connectionString = $"Data Source={Path.Combine(atrium.OwnDirectory, "app.db")}";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

// Keys that encrypt the scheduled backup's passphrase: in this app's folder,
// sealed with DPAPI to this Windows account where available.
var keys = builder.Services.AddDataProtection()
    .SetApplicationName("Atrium.BackupRestore")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(atrium.OwnDirectory, "keys")));
if (OperatingSystem.IsWindows()) keys.ProtectKeysWithDpapi();

builder.Services.AddSingleton<AppActivity>();
builder.Services.AddSingleton<BackupService>();
builder.Services.AddSingleton<RestoreService>();
builder.Services.AddSingleton<ScheduleService>();
builder.Services.AddHostedService<BackupScheduler>();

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

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await context.Database.EnsureCreatedAsync();
    // EnsureCreated never changes an existing database: add tables/columns the model gained since.
    await SchemaReconciler.ReconcileAsync(context, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaReconciler"));
    // Staged restores and work files from an earlier run are not resumed.
    scope.ServiceProvider.GetRequiredService<RestoreService>().ClearStaging();
    RestoreService.TryDeleteDirectory(atrium.WorkRoot);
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

if (!app.Environment.IsDevelopment())
{
    app.MapFallbackToFile("index.html");
}

app.Run();

/// <summary>Visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program;
