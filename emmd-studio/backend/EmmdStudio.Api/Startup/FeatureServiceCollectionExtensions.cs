using EmmdStudio.Api.Services;

namespace EmmdStudio.Api.Startup;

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
        services.AddScoped<OrganizationService>();
        services.AddSingleton<EmmdSealService>();
        return services;
    }
}
