using InteractionIntel.Api.Services;

namespace InteractionIntel.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {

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

        // Signal (interaction intelligence) and live meetings. Every capture
        // source is registered whether or not it can run here: the registry
        // reports availability so the UI can explain why a source is greyed out.
        services.AddScoped<InteractionService>();
        // Recorder library: ffmpeg helpers, speech-to-text with timestamps, recordings store.
        services.AddSingleton<MediaTools>();
        services.AddScoped<SpeechTranscriber>();
        services.AddScoped<RecordingService>();
        services.AddSingleton<NotificationBroker>();
        services.AddScoped<JobLogService>();
        services.AddSingleton<WebhookDispatcher>();
        return services;
    }
}
