using System.Security.Cryptography;
using System.Text;
using PdfAI.API.Mcp;
using PdfAI.API.Middleware;
using PdfAI.API.Services;
using PdfAI.API.Services.Ocr;

const string McpStdioFlag = "--mcp-stdio";
const string McpRoute = "/mcp";

if (args.Contains(McpStdioFlag))
{
    await RunMcpStdioAsync(args.Where(arg => arg != McpStdioFlag).ToArray());
    return;
}

var builder = WebApplication.CreateBuilder(args);

// appsettings.example.json (committed) supplies the defaults; appsettings.json
// (git-ignored, optional) and environment variables override it.
builder.Configuration.Sources.Insert(0, new Microsoft.Extensions.Configuration.Json.JsonConfigurationSource
{
    Path = "appsettings.example.json", Optional = true, ReloadOnChange = false,
});
// Allow up to 100 MB uploads
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 104_857_600);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 104_857_600;
    o.ValueLengthLimit         = 104_857_600;
});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Only this app's own screens may call it from a browser: the Vite dev server
// (http://localhost:5302) by default, or whatever Cors:AllowedOrigins lists. When
// the built screens are served from wwwroot they share the API's origin and need
// no CORS at all.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() is { Length: > 0 } configured
    ? configured
    : new[] { "http://localhost:5302", "http://127.0.0.1:5302" };
builder.Services.AddCors(options =>
{
    options.AddPolicy("Open", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .WithExposedHeaders("X-Ocr-Page-Count", "X-Redacted-Word-Count", "X-Redacted-Page-Count");
    });
});

AddPdfServices(builder.Services);
builder.Services.AddSingleton<ViewerDocumentStore>();
builder.Services.AddSingleton<ViewerSettingsStore>();

// MCP tools read and write server files, so the HTTP endpoint only exists once a key and folder are configured.
var mcpApiKey = builder.Configuration["Mcp:ApiKey"];
var mcpEnabled = !string.IsNullOrWhiteSpace(mcpApiKey) && !string.IsNullOrWhiteSpace(builder.Configuration["Mcp:WorkspaceRoot"]);
if (mcpEnabled)
{
    builder.Services.AddSingleton<McpWorkspace>();
    builder.Services.AddMcpServer()
        .WithHttpTransport(options => options.Stateless = true)
        .WithTools<PdfMcpTools>();
}

builder.Services.Configure<IISServerOptions>(options =>
{
    options.MaxRequestBodySize = 104857600; // 100 MB
});

var app = builder.Build();

// This app has no sign-in, so by default it only answers its own pages on this
// machine (Middleware/LocalMode.cs; LocalMode:Enabled defaults to true here).
app.UseLocalModeGuard();
app.UseJsonExceptionHandler();
app.UseBaselineSecurityHeaders(app.Environment);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    // A release build (launcher/scripts/build-apps.mjs) puts the built screens in
    // wwwroot, so one process serves API + screens.
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

// CORS comes first so that browsers' preflight requests are answered before any other handling.
app.UseCors("Open");

// Runs before routing, because it rewrites JSON requests onto the normal /api/pdf routes.
app.UseMiddleware<JsonDocumentMiddleware>();
app.UseRouting();

if (mcpEnabled)
{
    var expectedKey = SHA256.HashData(Encoding.UTF8.GetBytes(mcpApiKey!));
    app.UseWhen(context => context.Request.Path.StartsWithSegments(McpRoute), branch => branch.Use(async (context, next) =>
    {
        var header = context.Request.Headers.Authorization.ToString();
        var provided = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..] : string.Empty;
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(provided)), expectedKey))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await next();
    }));
}

app.UseHttpsRedirection();
app.MapControllers();
if (mcpEnabled)
    app.MapMcp(McpRoute);

if (!app.Environment.IsDevelopment())
    app.MapFallbackToFile("index.html");

app.Run();

static void AddPdfServices(IServiceCollection services)
{
    services.AddScoped<PdfToolRunner>();
    services.AddScoped<TesseractOcrEngine>();
    services.AddScoped<IOcrEngine>(provider => provider.GetRequiredService<TesseractOcrEngine>());
    services.AddHttpClient<SidecarOcrEngine>();
    services.AddScoped<IOcrEngine>(provider => provider.GetRequiredService<SidecarOcrEngine>());
    services.AddScoped<OcrService>();
    services.AddScoped<PdfLayoutService>();
    services.AddScoped<PdfCompressionService>();
    services.AddScoped<PdfToolkitService>();
    services.AddScoped<DocumentConversionService>();
    services.AddScoped<PdfProcessingService>();
    services.AddScoped<PdfCompareService>();
    services.AddScoped<ValidationAgentService>();
    services.AddScoped<AiReviewService>();
}

// Runs as a local process for one client. Standard output carries the MCP protocol, so logs go to standard error.
static async Task RunMcpStdioAsync(string[] arguments)
{
    var builder = Host.CreateApplicationBuilder(arguments);
    builder.Logging.ClearProviders();
    builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

    AddPdfServices(builder.Services);
    builder.Services.AddSingleton<McpWorkspace>();
    builder.Services.AddMcpServer()
        .WithStdioServerTransport()
        .WithTools<PdfMcpTools>();

    await builder.Build().RunAsync();
}

// Lets the integration tests host the app.
public partial class Program;
