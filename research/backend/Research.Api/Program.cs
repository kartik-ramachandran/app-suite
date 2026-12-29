using Microsoft.EntityFrameworkCore;
using Research.Api.Data;
using Research.Api.Middleware;
using Research.Api.Services;
using Research.Api.Startup;

// Log background-thread and unobserved-task exceptions, and stop unobserved
// task faults from tearing down the process.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    Console.Error.WriteLine($"[FATAL] Unhandled exception (terminating={e.IsTerminating}): {e.ExceptionObject}");
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    Console.Error.WriteLine($"[WARN] Unobserved task exception (neutralized): {e.Exception}");
    e.SetObserved();
};

var builder = WebApplication.CreateBuilder(args);

// Development: fail at startup (not on the first request that needs it) when a
// service is missing a dependency or a singleton captures a scoped service.
if (builder.Environment.IsDevelopment())
{
    builder.Host.UseDefaultServiceProvider(o =>
    {
        o.ValidateOnBuild = true;
        o.ValidateScopes = true;
    });
}

// Uploads (photos, documents) up to 100 MB — same limit as the parent app.
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 104_857_600);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 104_857_600;
    o.ValueLengthLimit = 104_857_600;
});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.CustomSchemaIds(t => (t.FullName ?? t.Name).Replace('+', '.')));
builder.Services.AddMemoryCache();

// SQLite (this app's code has no PostgreSQL-specific parts, so it ships SQLite only).
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<PromptDbContext>(options =>
    options.UseSqlite(connectionString ?? "Data Source=research.db"));

// Startup/*.cs: the parent app's registrations, filtered to what this app has.
builder.Services
    .AddAppAuthentication(builder.Configuration, builder.Environment)
    .AddAppRateLimiting()
    .AddAppCors(builder.Configuration)
    .AddAiProviders(builder.Configuration)
    .AddFeatureServices()
    .AddBackgroundWork();

var app = builder.Build();

// Local mode (no sign-in) is loopback-only; this guard enforces it. No-op when off.
app.UseLocalModeGuard();

// Resolve the secrets key now so a missing/unwritable key fails startup with a
// clear message instead of surfacing on the first credential read.
_ = app.Services.GetRequiredService<SecretProtector>();

// Schema: EF entities via EnsureCreated on a new database; SchemaReconciler then adds
// any table or column the model gained since the database was created (EnsureCreated
// never alters an existing database). Then the raw-SQL tables this app uses
// (Bills, InklingDocs, MealLog, Medicines, Plants, Receipts, StudyDocs, StudyReviews, TravelGuides, WardrobeItems, WardrobeOutfits, Warranties, WebhookSubscriptions, WhiteboardSessions). A failing step stops startup.
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<PromptDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SchemaBootstrap");
    await context.Database.EnsureCreatedAsync();
    await SchemaReconciler.ReconcileAsync(context, logger);
    await SchemaBootstrap.ApplyAsync(context, logger);

    // Seed data copied from the parent's startup (idempotent). Seeded rows are owned by a
    // password-less, inactive library user that can never sign in.
    await SeedUser.EnsureAsync(context);
    await Research.Api.Data.PersonaTemplateSeeder.SeedPersonaTemplates(context);
}

app.UseRawConnectionCapture();
app.UseForwardedHeaders(SecurityServiceCollectionExtensions.BuildForwardedHeadersOptions(app.Configuration));
app.UseJsonExceptionHandler();
app.UseBaselineSecurityHeaders(app.Environment);
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}
app.UseCors(SecurityServiceCollectionExtensions.CorsPolicy);
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseMiddleware<Research.Api.Middleware.FrontendGuardMiddleware>();
app.MapControllers();
if (!app.Environment.IsDevelopment())
    app.MapFallbackToFile("index.html");

app.Run();
