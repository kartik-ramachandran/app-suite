using Microsoft.EntityFrameworkCore;
using HomeGarage.Api.Data;
using HomeGarage.Api.Features;
using HomeGarage.Api.Middleware;
using HomeGarage.Api.Services;
using HomeGarage.Api.Startup;

var builder = WebApplication.CreateBuilder(args);

// Photos travel as data: URIs inside JSON; nothing legitimate is bigger than this.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 8 * 1024 * 1024);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// SQLite. Atrium passes ConnectionStrings__DefaultConnection (app.db in the app's data
// folder); run on its own, the database is app.db in APP_DATA_DIR or the program folder.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
    connectionString = $"Data Source={Path.Combine(AppData.Root(builder.Environment), "app.db")}";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));

builder.Services.AddHttpClient();
builder.Services.AddScoped<AzureVisionService>();
builder.Services.AddScoped<HomeLogStore>();
builder.Services.AddScoped<IUpcomingWriter, HomeLogUpcoming>();
builder.Services.AddScoped<HomeLogUpcoming>();
builder.Services.AddHostedService<UpcomingRefresher>();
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
// feature tables are raw SQL with IF NOT EXISTS (Data/Schema.cs), so a wiped
// database heals itself and nothing is ever dropped.
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await context.Database.EnsureCreatedAsync();
    await SchemaReconciler.ReconcileAsync(context, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaReconciler"));
    await Schema.EnsureAsync(context);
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

/// <summary>Visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program;
