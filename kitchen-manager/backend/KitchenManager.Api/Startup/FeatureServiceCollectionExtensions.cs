using KitchenManager.Api.Data.Repositories;
using KitchenManager.Api.Services;

namespace KitchenManager.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddScoped<BookExtractionService>();
        services.AddScoped<IngredientNormaliser>();
        services.AddSingleton<BookStorageService>();
        services.AddScoped<KitchenAssistant>();
        services.AddScoped<KitchenRepository>();

        // Life tracker.
        services.AddScoped<LifeSafetyService>();
        return services;
    }
}
