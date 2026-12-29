using LifeManager.Api.Data.Repositories;
using LifeManager.Api.Services;

namespace LifeManager.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddScoped<KitchenAssistant>();
        services.AddScoped<KitchenRepository>();

        // Prompt operations: pricing, tracing, testing, linting, teams.
        services.AddSingleton<JsonSchemaValidator>();

        // Life tracker.
        services.AddScoped<LifeSafetyService>();
        services.AddScoped<NextActionService>();   // stateless, but depends on scoped AI/logging services
        services.AddScoped<LifeNarrativeService>();
        return services;
    }
}
