using StudyManager.Api.Data.Repositories;
using StudyManager.Api.Services;

namespace StudyManager.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddSingleton<BookStorageService>();
        services.AddScoped<WebSearchService>();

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
        services.AddScoped<KitchenAssistant>();
        services.AddScoped<KitchenRepository>();
        services.AddSingleton<NotificationBroker>();
        services.AddScoped<JobLogService>();
        services.AddSingleton<WebhookDispatcher>();

        // Life tracker.
        services.AddScoped<LifeSafetyService>();
        return services;
    }
}
