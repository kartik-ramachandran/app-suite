using Microsoft.EntityFrameworkCore;
using People.Api.Data;
using People.Api.Middleware;
using People.Api.Services;
using People.Api.Services.Atrium;
using People.Api.Startup;

var builder = WebApplication.CreateBuilder(args);
// Every query at Information drowns the log (the background jobs run every minute).
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// SQLite by default (Atrium passes ConnectionStrings__DefaultConnection = <data folder>/app.db).
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (builder.Configuration.GetValue<bool>("UsePostgreSQL") && !string.IsNullOrEmpty(connectionString))
    builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
else
    builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString ?? "Data Source=people.db"));

builder.Services.AddScoped<AiClient>();
builder.Services.AddSingleton<AppLinks>();
builder.Services.AddScoped<SiblingSources>();
builder.Services.AddScoped<CardScan>();
builder.Services.AddScoped<PeopleService>();
builder.Services.AddSingleton<UpcomingRefresher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UpcomingRefresher>());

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

// Schema: EnsureCreated builds a new database from the EF model; SchemaReconciler
// adds any table, column or index a newer version has to an existing one.
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await context.Database.EnsureCreatedAsync();
    await SchemaReconciler.ReconcileAsync(context, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaReconciler"));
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

/// <summary>Visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program;
