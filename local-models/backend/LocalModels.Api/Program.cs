using Microsoft.EntityFrameworkCore;
using LocalModels.Api.Data;
using LocalModels.Api.Middleware;
using LocalModels.Api.Ollama;
using LocalModels.Api.Startup;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
// Each SQL command at Information floods the log Atrium shows; keep warnings and errors.
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);

// Atrium passes APP_DATA_DIR (this app's own data folder) and app.db inside it.
var defaultModel = new DefaultModelFile(builder.Configuration, builder.Environment);
Directory.CreateDirectory(defaultModel.Directory);
builder.Services.AddSingleton(defaultModel);
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString) || connectionString.Trim() == "Data Source=app.db")
    connectionString = $"Data Source={Path.Combine(defaultModel.Directory, "app.db")}";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

// The Ollama Atrium gives every app (Ollama__BaseUrl), loopback only. Its client
// uses no proxy and follows no redirects, so calls can't be sent anywhere else.
builder.Services.AddSingleton(sp => new OllamaSettings(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddHttpClient(OllamaAdminClient.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(4) });
builder.Services.AddScoped<OllamaAdminClient>();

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
    await SchemaReconciler.ReconcileAsync(context, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaReconciler"));
}

if (!app.Environment.IsDevelopment())
{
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
