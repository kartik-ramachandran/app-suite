using Prism.Api.Services;

namespace Prism.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddScoped<KnowledgeWeaverService>();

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

        // Prism, organisations, EMMD, notifications, module job log.
        services.AddScoped<PrismService>();
        services.AddSingleton<NotificationBroker>();
        services.AddScoped<JobLogService>();
        services.AddSingleton<WebhookDispatcher>();
        return services;
    }
}
