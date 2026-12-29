using BookReader.Api.Data.Repositories;
using BookReader.Api.Services;

namespace BookReader.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        // Book reader: parsing, AI casting, speech.
        services.AddScoped<BookParserService>();
        services.AddScoped<BookAnalysisService>();
        services.AddScoped<BookExtractionService>();
        services.AddScoped<IngredientNormaliser>();
        services.AddScoped<BookSpeechService>();
        services.AddSingleton<BookStorageService>();
        services.AddScoped<WebSearchService>();

        // Snap tools: SQL in repositories, AI prompts and parsing in assistants.
        services.AddScoped<StudyDesigner>();
        services.AddScoped<StudyRepository>();
        services.AddSingleton<NotificationBroker>();
        services.AddScoped<JobLogService>();
        services.AddSingleton<WebhookDispatcher>();
        return services;
    }
}
