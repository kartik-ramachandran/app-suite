using PlantDoctor.Api.Data.Repositories;
using PlantDoctor.Api.Services;

namespace PlantDoctor.Api.Startup;

public static class FeatureServiceCollectionExtensions
{
    /// <summary>Request-scoped feature services, grouped by product area.</summary>
    public static IServiceCollection AddFeatureServices(this IServiceCollection services)
    {
        services.AddScoped<KitchenAssistant>();
        services.AddScoped<KitchenRepository>();

        // Life tracker.
        services.AddScoped<LifeSafetyService>();
        return services;
    }
}
