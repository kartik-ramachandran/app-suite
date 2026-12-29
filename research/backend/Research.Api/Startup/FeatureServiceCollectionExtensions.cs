using Research.Api.Data.Repositories;
using Research.Api.Services;

namespace Research.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddSingleton<BookStorageService>();
        services.AddScoped<KnowledgeWeaverService>();
        services.AddScoped<KnowledgeBackfillService>();
        services.AddScoped<WebSearchService>();
        services.AddScoped<SwarmService>();

        // Snappdf.
        services.AddScoped<PdfAI.API.Services.DocumentExtractionService>();
        services.AddScoped<PdfAI.API.Services.DocumentConversionService>();
        services.AddScoped<PdfAI.API.Services.PdfProcessingService>();
        services.AddScoped<PdfAI.API.Services.PdfOverlayService>();
        services.AddScoped<PdfAI.API.Services.PdfCompareService>();
        services.AddScoped<PdfAI.API.Services.PdfFormService>();
        services.AddScoped<PdfAI.API.Services.PdfRedactionService>();
        services.AddScoped<PdfAI.API.Services.PdfArchiveService>();
        services.AddScoped<PdfAI.API.Services.ValidationAgentService>();

        // Snap tools: SQL in repositories, AI prompts and parsing in assistants.
        services.AddScoped<StudyDesigner>();
        services.AddScoped<StudyRepository>();
        services.AddSingleton<NotificationBroker>();
        services.AddScoped<JobLogService>();
        services.AddSingleton<WebhookDispatcher>();
        services.AddScoped<TeamService>();
        return services;
    }
}
